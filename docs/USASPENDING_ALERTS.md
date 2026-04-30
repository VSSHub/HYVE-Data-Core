# USAspending Major Award Alerts

This monitor polls USAspending.gov for newly visible contract awards above a configured threshold, then sends alerts to the console, a webhook, or email.

Important limitation: USAspending is not a live trading feed. Awards appear after agency reporting and USAspending ingestion. This tool alerts as soon as the public API exposes a matching award and the poller sees it.

## Quick Start

```powershell
Copy-Item tools\usaspending_alerts.example.json tools\usaspending_alerts.local.json
python tools\usaspending_alerts.py --config tools\usaspending_alerts.local.json --once --dry-run --no-state
python tools\usaspending_alerts.py --config tools\usaspending_alerts.local.json
```

The default threshold is `$50,000,000`.

## How It Filters

The tool calls the official USAspending Advanced Award Search API:

```text
https://api.usaspending.gov/api/v2/search/spending_by_award/
```

Default filters:

```text
award_type_codes = A, B, C, D
minimum_award_amount = 50000000
lookback_days = 3
industries = defense/aerospace, medical, software/cloud/IT, engineering/R&D
```

Industry matching uses `NAICS` and `PSC` prefixes. Edit these arrays in `tools/usaspending_alerts.local.json`:

```json
"naics_prefixes": ["3254", "334", "3364", "3391", "621", "5112", "5182", "5413", "5415", "5417"],
"psc_prefixes": ["A", "B5", "D", "Q", "R4", "65", "66", "70"]
```

## Small And Mid Cap Targeting

USAspending does not include market cap or ticker data. Use these practical controls:

```json
"recipient_denylist_contains": ["LOCKHEED", "BOEING", "NORTHROP"],
"recipient_allowlist_contains": []
```

Leave the allowlist empty for broad discovery. Add substrings to the allowlist when you have a curated set of public small/mid-cap companies or supplier names.

## Alerts

Console alerts are enabled by default.

For Slack, Discord, Zapier, Make, or a custom endpoint, set:

```json
"webhook_url": "https://..."
```

For email:

```json
"email": {
  "enabled": true,
  "smtp_host": "smtp.example.com",
  "smtp_port": 587,
  "smtp_username": "alerts@example.com",
  "smtp_password_env": "USASPENDING_ALERT_SMTP_PASSWORD",
  "from": "alerts@example.com",
  "to": ["you@example.com"],
  "use_tls": true
}
```

Then set the password in PowerShell:

```powershell
$env:USASPENDING_ALERT_SMTP_PASSWORD="your-password-or-app-password"
```

## Run At Startup

Use Windows Task Scheduler to run:

```powershell
python C:\Users\PTMaj\Desktop\HYVE-SSDBooster\tools\usaspending_alerts.py --config C:\Users\PTMaj\Desktop\HYVE-SSDBooster\tools\usaspending_alerts.local.json
```

Recommended poll interval is 5 minutes or higher. Shorter polling will not make agency data publish faster and may be unfriendly to the public API.
