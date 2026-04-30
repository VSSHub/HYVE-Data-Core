#!/usr/bin/env python3
"""
Poll USAspending.gov for large contract awards and send notifications.

This is an alerting/research utility, not investment advice. USAspending data is
published after agency reporting pipelines run, so "instant" means "as soon as
the public API exposes the award and this poller sees it."
"""

from __future__ import annotations

import argparse
import datetime as dt
import email.message
import json
import os
import smtplib
import sys
import time
import traceback
import urllib.error
import urllib.request
from pathlib import Path
from typing import Any


API_URL = "https://api.usaspending.gov/api/v2/search/spending_by_award/"
AWARD_FIELDS = [
    "Award ID",
    "Recipient Name",
    "Recipient UEI",
    "Recipient DUNS Number",
    "Start Date",
    "End Date",
    "Award Amount",
    "Awarding Agency",
    "Awarding Sub Agency",
    "Funding Agency",
    "Funding Sub Agency",
    "Contract Award Type",
    "NAICS",
    "PSC",
    "Description",
    "Last Modified Date",
    "generated_internal_id",
]


def utc_now() -> dt.datetime:
    return dt.datetime.now(dt.timezone.utc)


def iso_date(value: dt.datetime) -> str:
    return value.date().isoformat()


def load_json(path: Path) -> dict[str, Any]:
    with path.open("r", encoding="utf-8") as handle:
        return json.load(handle)


def save_json(path: Path, data: dict[str, Any]) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    tmp = path.with_suffix(path.suffix + ".tmp")
    with tmp.open("w", encoding="utf-8") as handle:
        json.dump(data, handle, indent=2, sort_keys=True)
        handle.write("\n")
    tmp.replace(path)


def log(config: dict[str, Any], message: str) -> None:
    line = f"{utc_now().isoformat(timespec='seconds')} {message}"
    print(line, flush=True)
    log_file = config.get("log_file")
    if log_file:
        path = Path(log_file)
        path.parent.mkdir(parents=True, exist_ok=True)
        with path.open("a", encoding="utf-8") as handle:
            handle.write(line + "\n")


def post_json(url: str, payload: dict[str, Any], timeout_seconds: int = 60) -> dict[str, Any]:
    body = json.dumps(payload).encode("utf-8")
    request = urllib.request.Request(
        url,
        data=body,
        headers={
            "Content-Type": "application/json",
            "User-Agent": "hyve-usaspending-award-alerts/1.0",
        },
        method="POST",
    )
    with urllib.request.urlopen(request, timeout=timeout_seconds) as response:
        return json.loads(response.read().decode("utf-8"))


def normalize_text(value: Any) -> str:
    if isinstance(value, dict):
        return str(value.get("code") or value.get("description") or "").upper()
    return str(value or "").upper()


def code_with_description(value: Any) -> str:
    if isinstance(value, dict):
        code = value.get("code") or "Unknown"
        description = value.get("description")
        return f"{code} - {description}" if description else str(code)
    return str(value or "Unknown")


def matches_any_prefix(value: Any, prefixes: list[str]) -> bool:
    if not prefixes:
        return True
    text = normalize_text(value).replace("-", "").replace(" ", "")
    return any(text.startswith(prefix.upper().replace("-", "").replace(" ", "")) for prefix in prefixes)


def passes_recipient_filters(award: dict[str, Any], config: dict[str, Any]) -> bool:
    filters = config.get("filters", {})
    recipient = normalize_text(award.get("Recipient Name"))

    allow = [normalize_text(item) for item in filters.get("recipient_allowlist_contains", [])]
    if allow and not any(item in recipient for item in allow):
        return False

    deny = [normalize_text(item) for item in filters.get("recipient_denylist_contains", [])]
    return not any(item in recipient for item in deny)


def passes_industry_filters(award: dict[str, Any], config: dict[str, Any]) -> bool:
    filters = config.get("filters", {})
    naics_prefixes = filters.get("naics_prefixes", [])
    psc_prefixes = filters.get("psc_prefixes", [])

    if matches_any_prefix(award.get("NAICS"), naics_prefixes):
        return True
    if matches_any_prefix(award.get("PSC"), psc_prefixes):
        return True
    return False


def award_key(award: dict[str, Any]) -> str:
    return str(
        award.get("generated_internal_id")
        or award.get("internal_id")
        or award.get("Award ID")
        or json.dumps(award, sort_keys=True)
    )


def build_payload(config: dict[str, Any], page: int) -> dict[str, Any]:
    end = utc_now()
    start = end - dt.timedelta(days=int(config.get("lookback_days", 3)))
    filters = config.get("filters", {})

    award_filters: dict[str, Any] = {
        "award_type_codes": filters.get("award_type_codes", ["A", "B", "C", "D"]),
        "time_period": [{"start_date": iso_date(start), "end_date": iso_date(end)}],
        "award_amounts": [{"lower_bound": float(config.get("minimum_award_amount", 50_000_000))}],
    }

    return {
        "subawards": False,
        "limit": 100,
        "page": page,
        "sort": "Last Modified Date",
        "order": "desc",
        "filters": award_filters,
        "fields": AWARD_FIELDS,
    }


def fetch_candidate_awards(config: dict[str, Any]) -> list[dict[str, Any]]:
    awards: list[dict[str, Any]] = []
    page = 1

    while True:
        response = post_json(API_URL, build_payload(config, page))
        results = response.get("results", [])
        for award in results:
            if passes_recipient_filters(award, config) and passes_industry_filters(award, config):
                awards.append(award)

        metadata = response.get("page_metadata", {})
        if not metadata.get("hasNext"):
            break
        page += 1

    return awards


def format_money(value: Any) -> str:
    try:
        return f"${float(value):,.0f}"
    except (TypeError, ValueError):
        return str(value or "unknown amount")


def award_url(award: dict[str, Any]) -> str:
    generated_id = award.get("generated_internal_id")
    if generated_id:
        return f"https://www.usaspending.gov/award/{generated_id}"
    award_id = urllib.request.pathname2url(str(award.get("Award ID") or ""))
    return f"https://www.usaspending.gov/search/?award_ids={award_id}"


def render_alert(award: dict[str, Any]) -> str:
    lines = [
        "USAspending major contract award alert",
        f"Recipient: {award.get('Recipient Name') or 'Unknown'}",
        f"Amount: {format_money(award.get('Award Amount'))}",
        f"Award ID: {award.get('Award ID') or 'Unknown'}",
        f"Start: {award.get('Start Date') or 'Unknown'}",
        f"Last modified: {award.get('Last Modified Date') or 'Unknown'}",
        f"Awarding agency: {award.get('Awarding Agency') or 'Unknown'}",
        f"Awarding sub-agency: {award.get('Awarding Sub Agency') or 'Unknown'}",
        f"NAICS: {code_with_description(award.get('NAICS'))}",
        f"PSC: {code_with_description(award.get('PSC'))}",
        f"Description: {award.get('Description') or 'No description'}",
        f"URL: {award_url(award)}",
    ]
    return "\n".join(lines)


def send_webhook(url: str, message: str, award: dict[str, Any]) -> None:
    payload = {"text": message, "award": award}
    post_json(url, payload, timeout_seconds=30)


def send_email(config: dict[str, Any], subject: str, body: str) -> None:
    email_config = config.get("alerts", {}).get("email", {})
    password_env = email_config.get("smtp_password_env", "USASPENDING_ALERT_SMTP_PASSWORD")
    password = os.environ.get(password_env, "")

    msg = email.message.EmailMessage()
    msg["Subject"] = subject
    msg["From"] = email_config["from"]
    msg["To"] = ", ".join(email_config["to"])
    msg.set_content(body)

    with smtplib.SMTP(email_config["smtp_host"], int(email_config.get("smtp_port", 587)), timeout=30) as smtp:
        if email_config.get("use_tls", True):
            smtp.starttls()
        if email_config.get("smtp_username"):
            smtp.login(email_config["smtp_username"], password)
        smtp.send_message(msg)


def send_alerts(config: dict[str, Any], award: dict[str, Any]) -> None:
    message = render_alert(award)
    alerts = config.get("alerts", {})

    if alerts.get("console", True):
        print("\n" + message + "\n", flush=True)

    webhook_url = alerts.get("webhook_url")
    if webhook_url:
        send_webhook(webhook_url, message, award)

    email_config = alerts.get("email", {})
    if email_config.get("enabled"):
        subject = f"Major award: {award.get('Recipient Name')} {format_money(award.get('Award Amount'))}"
        send_email(config, subject, message)


def load_state(config: dict[str, Any]) -> dict[str, Any]:
    path = Path(config.get("state_file", "tools/usaspending_alerts.state.json"))
    if path.exists():
        return load_json(path)
    return {"seen_awards": {}, "created_at": utc_now().isoformat(timespec="seconds")}


def save_state(config: dict[str, Any], state: dict[str, Any]) -> None:
    save_json(Path(config.get("state_file", "tools/usaspending_alerts.state.json")), state)


def run_once(config: dict[str, Any]) -> int:
    state = load_state(config)
    seen = state.setdefault("seen_awards", {})
    awards = fetch_candidate_awards(config)
    new_awards = [award for award in awards if award_key(award) not in seen]

    for award in new_awards:
        key = award_key(award)
        if not config.get("dry_run", False):
            send_alerts(config, award)
        seen[key] = {
            "recipient": award.get("Recipient Name"),
            "award_id": award.get("Award ID"),
            "amount": award.get("Award Amount"),
            "first_seen_at": utc_now().isoformat(timespec="seconds"),
        }

    state["last_checked_at"] = utc_now().isoformat(timespec="seconds")
    state["last_candidate_count"] = len(awards)
    save_state(config, state)
    log(config, f"checked={len(awards)} new={len(new_awards)}")
    return len(new_awards)


def run_forever(config: dict[str, Any]) -> None:
    interval = int(config.get("poll_interval_seconds", 300))
    while True:
        try:
            run_once(config)
        except Exception as exc:  # Keep a long-running monitor alive.
            log(config, f"ERROR {exc}")
            log(config, traceback.format_exc())
        time.sleep(interval)


def parse_args(argv: list[str]) -> argparse.Namespace:
    parser = argparse.ArgumentParser(description="USAspending major-award alert monitor")
    parser.add_argument("--config", default="tools/usaspending_alerts.example.json", help="Path to JSON config")
    parser.add_argument("--once", action="store_true", help="Run one poll and exit")
    parser.add_argument("--dry-run", action="store_true", help="Do not send alerts; still update state")
    parser.add_argument("--no-state", action="store_true", help="Use a temporary empty state for this run")
    return parser.parse_args(argv)


def main(argv: list[str]) -> int:
    args = parse_args(argv)
    config_path = Path(args.config)
    config = load_json(config_path)
    if args.dry_run:
        config["dry_run"] = True
    if args.no_state:
        config["state_file"] = str(config_path.with_suffix(".scratch-state.json"))
        Path(config["state_file"]).unlink(missing_ok=True)

    if args.once:
        run_once(config)
    else:
        run_forever(config)
    return 0


if __name__ == "__main__":
    try:
        raise SystemExit(main(sys.argv[1:]))
    except KeyboardInterrupt:
        print("\nStopped.", file=sys.stderr)
        raise SystemExit(130)
    except urllib.error.HTTPError as exc:
        print(f"HTTP error from USAspending: {exc.code} {exc.reason}", file=sys.stderr)
        print(exc.read().decode("utf-8", errors="replace"), file=sys.stderr)
        raise SystemExit(1)
