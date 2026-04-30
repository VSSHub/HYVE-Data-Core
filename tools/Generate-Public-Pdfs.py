from __future__ import annotations

from html import escape
from pathlib import Path
from typing import Iterable

from reportlab.lib import colors
from reportlab.lib.enums import TA_CENTER, TA_LEFT
from reportlab.lib.pagesizes import LETTER
from reportlab.lib.styles import ParagraphStyle, getSampleStyleSheet
from reportlab.lib.units import inch
from reportlab.platypus import (
    Image,
    KeepTogether,
    PageBreak,
    Paragraph,
    SimpleDocTemplate,
    Spacer,
    Table,
    TableStyle,
)


ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / "docs" / "public"
LOGO = ROOT / "assets" / "branding" / "hyve-data-core-icon.png"

NAVY = colors.HexColor("#102029")
TEAL = colors.HexColor("#27C7B8")
GOLD = colors.HexColor("#F2B84B")
INK = colors.HexColor("#1C2D36")
SLATE = colors.HexColor("#52636E")
MIST = colors.HexColor("#EEF3F4")
PALE_TEAL = colors.HexColor("#E8F7F5")
PALE_GOLD = colors.HexColor("#FFF4D7")
WHITE = colors.white

PAGE_WIDTH, PAGE_HEIGHT = LETTER
LEFT_MARGIN = 0.68 * inch
RIGHT_MARGIN = 0.68 * inch
TOP_MARGIN = 0.66 * inch
BOTTOM_MARGIN = 0.62 * inch
CONTENT_WIDTH = PAGE_WIDTH - LEFT_MARGIN - RIGHT_MARGIN


def styles() -> dict[str, ParagraphStyle]:
    base = getSampleStyleSheet()
    return {
        "title": ParagraphStyle(
            "HYVETitle",
            parent=base["Title"],
            fontName="Helvetica-Bold",
            fontSize=28,
            leading=32,
            textColor=NAVY,
            alignment=TA_CENTER,
            spaceAfter=12,
        ),
        "cover_product": ParagraphStyle(
            "HYVECoverProduct",
            parent=base["Normal"],
            fontName="Helvetica-Bold",
            fontSize=14,
            leading=17,
            textColor=TEAL,
            alignment=TA_CENTER,
            spaceAfter=8,
        ),
        "subtitle": ParagraphStyle(
            "HYVESubtitle",
            parent=base["Normal"],
            fontName="Helvetica",
            fontSize=12.5,
            leading=16,
            textColor=SLATE,
            alignment=TA_CENTER,
            spaceAfter=12,
        ),
        "h1": ParagraphStyle(
            "HYVEH1",
            parent=base["Heading1"],
            fontName="Helvetica-Bold",
            fontSize=17,
            leading=20,
            textColor=NAVY,
            spaceBefore=13,
            spaceAfter=7,
            keepWithNext=True,
        ),
        "h2": ParagraphStyle(
            "HYVEH2",
            parent=base["Heading2"],
            fontName="Helvetica-Bold",
            fontSize=12.6,
            leading=15,
            textColor=NAVY,
            spaceBefore=10,
            spaceAfter=5,
            keepWithNext=True,
        ),
        "h3": ParagraphStyle(
            "HYVEH3",
            parent=base["Heading3"],
            fontName="Helvetica-Bold",
            fontSize=10.8,
            leading=13,
            textColor=SLATE,
            spaceBefore=7,
            spaceAfter=4,
            keepWithNext=True,
        ),
        "body": ParagraphStyle(
            "HYVEBody",
            parent=base["BodyText"],
            fontName="Helvetica",
            fontSize=9.55,
            leading=12.1,
            textColor=INK,
            spaceAfter=5.6,
        ),
        "small": ParagraphStyle(
            "HYVESmall",
            parent=base["BodyText"],
            fontName="Helvetica",
            fontSize=8.45,
            leading=10.6,
            textColor=INK,
            spaceAfter=2,
        ),
        "small_bold": ParagraphStyle(
            "HYVESmallBold",
            parent=base["BodyText"],
            fontName="Helvetica-Bold",
            fontSize=8.6,
            leading=10.7,
            textColor=INK,
            spaceAfter=2,
        ),
        "table_header": ParagraphStyle(
            "HYVETableHeader",
            parent=base["BodyText"],
            fontName="Helvetica-Bold",
            fontSize=8.6,
            leading=10.7,
            textColor=WHITE,
            spaceAfter=2,
        ),
        "number_cell": ParagraphStyle(
            "HYVENumberCell",
            parent=base["BodyText"],
            fontName="Helvetica-Bold",
            fontSize=8.6,
            leading=10.7,
            textColor=WHITE,
            spaceAfter=2,
            alignment=TA_CENTER,
        ),
        "code": ParagraphStyle(
            "HYVECode",
            parent=base["Code"],
            fontName="Courier",
            fontSize=7.25,
            leading=9.2,
            textColor=NAVY,
            leftIndent=0,
            rightIndent=0,
            spaceAfter=0,
        ),
        "toc": ParagraphStyle(
            "HYVEToc",
            parent=base["BodyText"],
            fontName="Helvetica",
            fontSize=9.7,
            leading=12.2,
            textColor=INK,
            leftIndent=12,
            firstLineIndent=-12,
            spaceAfter=4,
        ),
        "footer": ParagraphStyle(
            "HYVEFooter",
            parent=base["BodyText"],
            fontName="Helvetica",
            fontSize=7.5,
            leading=9,
            textColor=SLATE,
            alignment=TA_CENTER,
        ),
    }


S = styles()


def text(value: str) -> str:
    return escape(value, quote=False).replace("\n", "<br/>")


def p(value: str, style: str = "body") -> Paragraph:
    return Paragraph(text(value), S[style])


def h1(value: str) -> Paragraph:
    return p(value, "h1")


def h2(value: str) -> Paragraph:
    return p(value, "h2")


def h3(value: str) -> Paragraph:
    return p(value, "h3")


def gap(points: float = 6) -> Spacer:
    return Spacer(1, points)


def bullets(items: Iterable[str]) -> list[Paragraph]:
    flow = []
    for item in items:
        flow.append(
            Paragraph(
                f"- {text(item)}",
                ParagraphStyle(
                    "HYVEBullet",
                    parent=S["body"],
                    leftIndent=14,
                    firstLineIndent=-9,
                    spaceAfter=3.2,
                ),
            )
        )
    return flow


def numbered(items: Iterable[str]) -> list[Paragraph]:
    flow = []
    for index, item in enumerate(items, 1):
        flow.append(
            Paragraph(
                f"{index}. {text(item)}",
                ParagraphStyle(
                    "HYVENumber",
                    parent=S["body"],
                    leftIndent=17,
                    firstLineIndent=-17,
                    spaceAfter=3.4,
                ),
            )
        )
    return flow


def para_cell(value: str, style: str = "small") -> Paragraph:
    return Paragraph(text(value), S[style])


def branded_table(
    rows: list[tuple[str, str]],
    headers: tuple[str, str] = ("Topic", "Detail"),
    widths: tuple[float, float] = (1.55, 5.59),
) -> Table:
    data = [[para_cell(headers[0], "table_header"), para_cell(headers[1], "table_header")]]
    for left, right in rows:
        data.append([para_cell(left, "small_bold"), para_cell(right, "small")])
    table = Table(data, colWidths=[widths[0] * inch, widths[1] * inch], hAlign="LEFT")
    table.setStyle(
        TableStyle(
            [
                ("BACKGROUND", (0, 0), (-1, 0), NAVY),
                ("TEXTCOLOR", (0, 0), (-1, 0), WHITE),
                ("BACKGROUND", (0, 1), (0, -1), PALE_TEAL),
                ("BACKGROUND", (1, 1), (1, -1), WHITE),
                ("GRID", (0, 0), (-1, -1), 0.35, colors.HexColor("#C8D3D7")),
                ("VALIGN", (0, 0), (-1, -1), "TOP"),
                ("LEFTPADDING", (0, 0), (-1, -1), 7),
                ("RIGHTPADDING", (0, 0), (-1, -1), 7),
                ("TOPPADDING", (0, 0), (-1, -1), 5),
                ("BOTTOMPADDING", (0, 0), (-1, -1), 5),
            ]
        )
    )
    return table


def process_table(rows: list[tuple[str, str]]) -> Table:
    return branded_table(rows, headers=("Stage", "What HYVE does"), widths=(1.55, 5.59))


def callout(title: str, value: str, fill=PALE_TEAL) -> Table:
    title_para = Paragraph(text(title), S["small_bold"])
    body_para = Paragraph(text(value), S["small"])
    table = Table([[title_para], [body_para]], colWidths=[CONTENT_WIDTH])
    table.setStyle(
        TableStyle(
            [
                ("BACKGROUND", (0, 0), (-1, -1), fill),
                ("BOX", (0, 0), (-1, -1), 0.45, colors.HexColor("#BFD2D7")),
                ("LINEBEFORE", (0, 0), (0, -1), 3.2, TEAL if fill == PALE_TEAL else GOLD),
                ("LEFTPADDING", (0, 0), (-1, -1), 10),
                ("RIGHTPADDING", (0, 0), (-1, -1), 10),
                ("TOPPADDING", (0, 0), (-1, -1), 6),
                ("BOTTOMPADDING", (0, 0), (-1, -1), 6),
            ]
        )
    )
    return table


def code_block(lines: Iterable[str]) -> Table:
    body = "<br/>".join(escape(line, quote=False) for line in lines)
    table = Table([[Paragraph(body, S["code"])]], colWidths=[CONTENT_WIDTH])
    table.setStyle(
        TableStyle(
            [
                ("BACKGROUND", (0, 0), (-1, -1), MIST),
                ("BOX", (0, 0), (-1, -1), 0.35, colors.HexColor("#C8D3D7")),
                ("LEFTPADDING", (0, 0), (-1, -1), 9),
                ("RIGHTPADDING", (0, 0), (-1, -1), 9),
                ("TOPPADDING", (0, 0), (-1, -1), 7),
                ("BOTTOMPADDING", (0, 0), (-1, -1), 7),
            ]
        )
    )
    return table


def data_flow_table(store: bool = True) -> Table:
    if store:
        stages = [
            ("1", "Read bytes"),
            ("2", "Compress"),
            ("3", "Encrypt"),
            ("4", "Chunk"),
            ("5", "Hash"),
            ("6", "Compile PSO"),
            ("7", "Write archive"),
            ("8", "Verify"),
        ]
    else:
        stages = [
            ("1", "Open core"),
            ("2", "Authenticate"),
            ("3", "Verify chunks"),
            ("4", "Reassemble"),
            ("5", "Decrypt"),
            ("6", "Decompress"),
            ("7", "Restore"),
            ("8", "Validate hash"),
        ]
    data = []
    for row_start in (0, 4):
        row = []
        for number, label in stages[row_start : row_start + 4]:
            row.extend([para_cell(number, "number_cell"), para_cell(label, "small")])
        data.append(row)
    table = Table(data, colWidths=[0.34 * inch, 1.38 * inch] * 4, hAlign="LEFT")
    table.setStyle(
        TableStyle(
            [
                ("BACKGROUND", (0, 0), (-1, -1), WHITE),
                ("BACKGROUND", (0, 0), (0, -1), NAVY),
                ("BACKGROUND", (2, 0), (2, -1), NAVY),
                ("BACKGROUND", (4, 0), (4, -1), NAVY),
                ("BACKGROUND", (6, 0), (6, -1), NAVY),
                ("TEXTCOLOR", (0, 0), (0, -1), WHITE),
                ("GRID", (0, 0), (-1, -1), 0.3, colors.HexColor("#C8D3D7")),
                ("VALIGN", (0, 0), (-1, -1), "MIDDLE"),
                ("LEFTPADDING", (0, 0), (-1, -1), 5),
                ("RIGHTPADDING", (0, 0), (-1, -1), 5),
                ("TOPPADDING", (0, 0), (-1, -1), 5),
                ("BOTTOMPADDING", (0, 0), (-1, -1), 5),
            ]
        )
    )
    return table


def cover(story: list, title: str, subtitle: str, doc_type: str) -> None:
    story.append(gap(14))
    if LOGO.exists():
        logo = Image(str(LOGO), width=1.05 * inch, height=1.05 * inch)
        logo.hAlign = "CENTER"
        story.append(logo)
        story.append(gap(8))
    story.append(p("HYVE Data Core", "cover_product"))
    story.append(p(title, "title"))
    story.append(p(subtitle, "subtitle"))
    story.append(gap(8))
    story.append(
        branded_table(
            [
                ("Document", doc_type),
                ("Product", "HYVE Data Core v1.0.0"),
                ("Creator", "Anthony S. Owens"),
                ("Publisher", "VibeSoftware Solutions, Wilson, NC"),
                ("Contact", "mAJIXX@VIBESOFTWARESOLUTIONS.COM"),
                ("Audience", "Public technical evaluators, operators, partners, and early users"),
                (
                    "Positioning",
                    "Pattern-based encrypted storage that verifies, protects, and recovers local data",
                ),
            ],
            headers=("Field", "Value"),
            widths=(1.42, 5.72),
        )
    )
    story.append(gap(13))
    story.append(
        callout(
            "Reality check",
            "HYVE is not infinite storage. It is a local software-first storage engine designed to make encrypted archives verifiable, repairable within policy limits, and restorable with hash validation.",
            fill=PALE_GOLD,
        )
    )
    story.append(PageBreak())


def toc(story: list, items: list[str]) -> None:
    story.append(h1("Contents"))
    for item in items:
        story.append(p(item, "toc"))
    story.append(PageBreak())


def add_header_footer(canvas, doc, title: str) -> None:
    canvas.saveState()
    page = canvas.getPageNumber()
    canvas.setStrokeColor(TEAL)
    canvas.setLineWidth(0.8)
    canvas.line(LEFT_MARGIN, PAGE_HEIGHT - 0.42 * inch, PAGE_WIDTH - RIGHT_MARGIN, PAGE_HEIGHT - 0.42 * inch)
    canvas.setFont("Helvetica-Bold", 7.5)
    canvas.setFillColor(SLATE)
    canvas.drawString(LEFT_MARGIN, PAGE_HEIGHT - 0.34 * inch, "HYVE Data Core")
    canvas.setFont("Helvetica", 7.2)
    canvas.drawRightString(PAGE_WIDTH - RIGHT_MARGIN, PAGE_HEIGHT - 0.34 * inch, "Public v1.0.0")
    canvas.setStrokeColor(colors.HexColor("#C8D3D7"))
    canvas.setLineWidth(0.45)
    canvas.line(LEFT_MARGIN, 0.43 * inch, PAGE_WIDTH - RIGHT_MARGIN, 0.43 * inch)
    canvas.setFont("Helvetica", 7.2)
    canvas.setFillColor(SLATE)
    canvas.drawCentredString(PAGE_WIDTH / 2, 0.28 * inch, f"{title} | Page {page}")
    canvas.restoreState()


def build_pdf(path: Path, title: str, story: list) -> None:
    doc = SimpleDocTemplate(
        str(path),
        pagesize=LETTER,
        leftMargin=LEFT_MARGIN,
        rightMargin=RIGHT_MARGIN,
        topMargin=TOP_MARGIN,
        bottomMargin=BOTTOM_MARGIN,
        title=title,
        author="Anthony S. Owens / VibeSoftware Solutions",
        subject="HYVE Data Core public document",
    )
    doc.build(story, onFirstPage=lambda c, d: add_header_footer(c, d, title), onLaterPages=lambda c, d: add_header_footer(c, d, title))


def tutorial_story() -> list:
    story: list = []
    cover(
        story,
        "Technical Use and Tutorial Guide",
        "How to create, verify, repair, restore, and explain HYVE Data Core archives",
        "Public Technical Guide",
    )
    toc(
        story,
        [
            "1. What HYVE Data Core is",
            "2. Archive concepts and directory layout",
            "3. Store and restore data flow",
            "4. First-run desktop tutorial",
            "5. CLI tutorial and command reference",
            "6. Verification, Doctor repair, and restore",
            "7. Passwords, Argon2id, keyfiles, and signed manifests",
            "8. Corruption testing and expected outcomes",
            "9. Troubleshooting and safe-use checklist",
        ],
    )

    story.append(h1("1. What HYVE Data Core Is"))
    story.append(
        p(
            "HYVE Data Core is a software-first storage engine and desktop application. It turns files into compressed, encrypted, chunked, integrity-checked .hyvedata archives with Reed-Solomon recovery shards and Pattern Signature Object metadata."
        )
    )
    story.append(
        callout(
            "Plain-English explanation",
            "A normal folder stores files. A HYVE core stores a protected data system: encrypted chunks, metadata that describes the chunks, recovery material, and integrity records that prove whether the archive is still trustworthy.",
            fill=PALE_TEAL,
        )
    )
    story.extend(
        bullets(
            [
                "Store smarter: compress and encrypt data before it is written as archive chunks.",
                "Verify constantly: check chunk existence, hashes, PSO consistency, recovery shards, root hash, and signed manifest state.",
                "Repair automatically: use Reed-Solomon shards when enough valid recovery material remains.",
                "Restore perfectly: validate restored file hashes against the original SHA-256 values.",
            ]
        )
    )
    story.append(
        branded_table(
            [
                ("Product", "HYVE Data Core"),
                ("Engine", "HYVE Data Core Engine"),
                ("File format", ".hyvedata directory archive"),
                ("CLI", "hyvedatacore"),
                ("Desktop", ".NET 8 Avalonia application"),
                ("Data unit", "Pattern Signature Object, or PSO"),
            ],
            headers=("Component", "Name"),
        )
    )

    story.append(h1("2. Archive Concepts and Directory Layout"))
    story.append(
        process_table(
            [
                ("Core", "A directory ending in .hyvedata that contains the archive system."),
                ("Chunk", "An encrypted AES-256-GCM payload file produced after compression."),
                ("PSO", "Pattern Signature Object metadata describing encrypted chunk structure."),
                ("Recovery shard", "Reed-Solomon data or parity material used by Doctor repair."),
                ("Signed manifest", "An HMAC-SHA256 signature over key archive configuration and integrity files."),
            ]
        )
    )
    story.append(h2("Directory layout"))
    story.append(
        code_block(
            [
                "mydata.hyvedata/",
                "  core_manifest.json",
                "  encryption.json",
                "  recovery_policy.json",
                "  file_index.db",
                "  files/file_0001.meta.json",
                "  chunks/chunk_000001.bin",
                "  pso/pso_000001.json",
                "  recovery/chunk_000001/*.shard",
                "  integrity/index_digest.sig",
                "  integrity/root_hash.sig",
                "  integrity/manifest_signature.json",
                "  staging/ADD-*.add.json",
            ]
        )
    )
    story.append(
        callout(
            "Operator rule",
            "Treat the .hyvedata folder as a managed archive. Do not manually edit files inside it except when running controlled corruption tests on a copy.",
            fill=PALE_GOLD,
        )
    )

    story.append(h1("3. Store and Restore Data Flow"))
    story.append(h2("Store flow"))
    story.append(data_flow_table(store=True))
    story.append(gap(6))
    story.append(h2("Restore flow"))
    story.append(data_flow_table(store=False))
    story.append(
        p(
            "HYVE intentionally verifies both before and after restore. Pre-restore checks prove the archive is structurally trustworthy. Post-restore hash validation proves the restored bytes match the original input file."
        )
    )

    story.append(h1("4. First-Run Desktop Tutorial"))
    story.append(
        p(
            "The desktop app is the recommended path for first-time users because it exposes the engine through guided controls, progress feedback, cancellation support, and the built-in tutorial tab."
        )
    )
    story.extend(
        numbered(
            [
                "Launch HYVE Data Core from the installer shortcut or the release folder.",
                "Enter a core name, then enter a strong password.",
                "Choose a recovery policy. Use standard for normal use, strong or max when repair capacity matters more than archive size.",
                "Choose PBKDF2 for compatibility or Argon2id for stronger password hardening.",
                "Optionally select a keyfile. Keep this file separate from the archive and never lose it.",
                "Select Create and choose where the .hyvedata core should be created.",
                "Select Add Files or Add Folder, then wait for progress to complete.",
                "Select Verify. A healthy result means the archive currently passes integrity checks.",
                "Select Restore into an empty folder and confirm the output files open correctly.",
            ]
        )
    )
    story.append(
        callout(
            "Do not skip restore testing",
            "Verification proves the archive structure is consistent. A restore test proves you can actually get the original files back with the password and keyfile you plan to keep.",
            fill=PALE_GOLD,
        )
    )

    story.append(PageBreak())
    story.append(h1("5. CLI Tutorial and Command Reference"))
    story.append(
        p(
            "The CLI is useful for scripted testing, support reproduction, repeatable backup workflows, and public demonstrations. Use password-stdin or password-env for safer automation instead of placing secrets directly in command history."
        )
    )
    story.append(
        code_block(
            [
                "echo test-password | hyvedatacore create --name \"Secure Core\" --out \"./secure.hyvedata\" --password-stdin --recovery strong --kdf argon2id --keyfile \"./hyve.key\" --progress",
                "echo test-password | hyvedatacore add --core \"./secure.hyvedata\" --path \"./files\" --password-stdin --keyfile \"./hyve.key\" --progress",
                "echo test-password | hyvedatacore verify --core \"./secure.hyvedata\" --password-stdin --keyfile \"./hyve.key\" --progress",
                "echo test-password | hyvedatacore doctor --core \"./secure.hyvedata\" --password-stdin --keyfile \"./hyve.key\"",
                "echo test-password | hyvedatacore restore --core \"./secure.hyvedata\" --out \"./restore\" --password-stdin --keyfile \"./hyve.key\" --progress",
            ]
        )
    )
    story.append(
        process_table(
            [
                ("create", "Creates the .hyvedata structure, encryption settings, recovery policy, index, root hash, and signed manifest."),
                ("add", "Hashes originals, compresses, encrypts chunks, writes PSO metadata, creates recovery shards, and verifies the result."),
                ("verify", "Checks password/keyfile authentication, manifest signature, index digest, chunks, PSO, recovery shards, and root hash."),
                ("doctor", "Attempts repair when chunks or recovery shards are missing or corrupted."),
                ("restore", "Reassembles, decrypts, decompresses, writes files, and validates restored SHA-256 hashes."),
            ]
        )
    )
    story.append(h2("Operational command notes"))
    story.extend(
        bullets(
            [
                "Use --progress for long add, verify, and restore operations so users see phase-level feedback.",
                "Use Ctrl+C in console workflows or the desktop cancel button to stop supported operations cleanly.",
                "Use a test core when demonstrating corruption. Never damage the only copy of real data.",
                "Export or save verification output when investigating archive health for support.",
            ]
        )
    )

    story.append(h1("6. Verification, Doctor Repair, and Restore"))
    story.append(
        branded_table(
            [
                ("Healthy", "All required checks passed. Restore testing is still recommended."),
                ("MissingChunks", "One or more encrypted chunk files are absent. Run Doctor to attempt recovery."),
                ("CorruptedChunks", "One or more chunks, PSO records, or shards do not match expected hashes. Run Doctor, then Verify again."),
                ("Unrecoverable", "The available data cannot prove or repair the archive. Preserve the damaged core and use another backup."),
            ],
            headers=("Result", "Meaning"),
        )
    )
    story.append(
        p(
            "Doctor can repair only within the selected recovery policy. For example, standard recovery creates data and parity material for each encrypted chunk; if too many shards are lost, the chunk cannot be reconstructed."
        )
    )

    story.append(h1("7. Passwords, Argon2id, Keyfiles, and Signed Manifests"))
    story.append(
        branded_table(
            [
                ("AES-256-GCM", "Encrypts and authenticates every chunk with a unique nonce."),
                ("PBKDF2-SHA256", "Default password-based key derivation for compatibility."),
                ("Argon2id", "Stronger password hardening option with memory-cost settings."),
                ("Keyfile", "Optional second factor combined with the password during key derivation."),
                ("Signed manifests", "HMAC-SHA256 signature over core manifest, encryption settings, recovery policy, index digest, and root hash."),
            ],
            headers=("Security layer", "Purpose"),
        )
    )
    story.append(
        callout(
            "Password and keyfile warning",
            "HYVE cannot recover a lost password or missing keyfile. If a core requires a keyfile, both the password and the exact keyfile are needed to open it.",
            fill=PALE_GOLD,
        )
    )

    story.append(h1("8. Corruption Testing and Expected Outcomes"))
    story.append(p("A serious storage tool must prove failure behavior. Use a test core, not your only copy of important data."))
    story.extend(
        numbered(
            [
                "Create a small test folder and add it to a new HYVE core.",
                "Run Verify and confirm Healthy.",
                "Restore to a separate folder and compare the restored files to the originals.",
                "Copy the entire .hyvedata core to a safe test location.",
                "Delete or edit one chunk_*.bin file in the test copy.",
                "Run Verify. HYVE should report MissingChunks or CorruptedChunks.",
                "Run Doctor. If enough recovery shards remain, it should repair and return Healthy.",
                "Restore again and confirm the original hash matches.",
                "Repeat with excessive damage. HYVE should fail clearly rather than silently restoring bad data.",
            ]
        )
    )
    story.append(
        callout(
            "Pass/fail rule",
            "HYVE should either restore bytes that match the original SHA-256 hash or fail clearly. A quiet, unverified restore is never considered success.",
            fill=PALE_TEAL,
        )
    )

    story.append(h1("9. Troubleshooting and Safe-Use Checklist"))
    story.append(
        branded_table(
            [
                ("Password authentication failed", "Check the password, password source, and keyfile path. A keyfile-protected core requires both."),
                ("Manifest signature mismatch", "Core configuration or integrity files changed. Treat the archive as unhealthy until investigated."),
                ("Index digest mismatch", "The SQLite index no longer matches the deterministic digest."),
                ("Root hash mismatch", "One or more archive files changed outside normal HYVE operations."),
                ("Restore hash mismatch", "Restored bytes did not match the original SHA-256 hash; HYVE rejects the restore."),
            ],
            headers=("Symptom", "Recommended response"),
        )
    )
    story.extend(
        bullets(
            [
                "Keep independent backups outside the HYVE core.",
                "Run Verify after every major add operation.",
                "Run periodic restore tests.",
                "Keep keyfiles separate from the archive and back them up securely.",
                "Export inspection reports when investigating damage.",
                "Do not edit files inside a .hyvedata core manually except in controlled tests.",
            ]
        )
    )
    story.append(h2("Minimum public demo script"))
    story.append(
        branded_table(
            [
                ("Create a test folder", "Use a few small files that are safe to publish or delete."),
                ("Create a core", "The .hyvedata directory appears with manifest, encryption, index, chunk, PSO, and integrity paths."),
                ("Add files", "Progress reaches completion and Verify returns Healthy."),
                ("Damage a copy", "Delete or edit one chunk in a copied test core, never the only archive."),
                ("Run Verify", "HYVE reports missing or corrupted material instead of silently trusting the archive."),
                ("Run Doctor and restore", "Doctor repairs within policy limits, Restore validates original SHA-256 hashes, or HYVE fails clearly."),
            ],
            headers=("Demo step", "Success signal"),
        )
    )
    return story


def white_paper_story() -> list:
    story: list = []
    cover(
        story,
        "Public White Paper",
        "Pattern-based encrypted storage for verifiable, repair-aware local archives",
        "Public White Paper",
    )
    toc(
        story,
        [
            "1. Executive summary",
            "2. The storage reliability problem",
            "3. HYVE design thesis",
            "4. Software architecture",
            "5. Pattern Signature Objects",
            "6. Integrity and recovery model",
            "7. Security model",
            "8. Differentiation, use cases, limits, and roadmap",
        ],
    )

    story.append(h1("1. Executive Summary"))
    story.append(
        p(
            "HYVE Data Core is a local storage engine that transforms files into encrypted, compressed, chunked, integrity-checked, and recovery-aware .hyvedata archives. Its purpose is not to promise infinite storage. Its purpose is to make stored data more structured, more inspectable, and more defensible against accidental damage."
        )
    )
    story.append(
        callout(
            "Core thesis",
            "The value of HYVE is the combination: encryption + compression + chunking + PSO metadata + integrity validation + recovery shards. Each layer is useful alone; together they form a stronger storage workflow.",
            fill=PALE_TEAL,
        )
    )
    story.append(
        p(
            "HYVE is designed for users who want local control over data while still receiving the operational discipline often associated with more complex archival systems: health checks, repair attempts, clear failure states, and validated restoration."
        )
    )

    story.append(h1("2. The Storage Reliability Problem"))
    story.append(
        p(
            "Conventional file storage often treats files as opaque payloads. A backup may exist, but users frequently discover corruption only when they try to restore. If damage is partial, many systems either fail late or provide limited information about what broke."
        )
    )
    story.extend(
        bullets(
            [
                "Users need to know whether archived data is still intact before a crisis.",
                "Encrypted storage should still provide structural verification without exposing plaintext.",
                "Recovery behavior should be explicit: repair when possible, fail correctly when not possible.",
                "Public claims must stay grounded in measurable software behavior.",
            ]
        )
    )
    story.append(
        branded_table(
            [
                ("Silent corruption", "A file or archive changes without immediate visible failure."),
                ("Restore uncertainty", "A backup looks complete until a recovery attempt exposes damage."),
                ("Weak explainability", "A system reports failure without identifying whether hashes, chunks, signatures, or metadata broke."),
                ("Secret exposure risk", "Some metadata approaches require plaintext visibility; HYVE's PSO layer describes encrypted chunks instead."),
            ],
            headers=("Problem", "Why it matters"),
        )
    )

    story.append(h1("3. HYVE Design Thesis"))
    story.append(
        process_table(
            [
                ("Store smarter", "Transform files into compressed encrypted chunks plus metadata, not loose opaque files."),
                ("Verify constantly", "Make health checks a first-class operation, not an afterthought."),
                ("Repair automatically", "Use Reed-Solomon recovery shards to reconstruct damaged chunks when within policy limits."),
                ("Restore perfectly", "Validate restored bytes against original SHA-256 hashes."),
            ]
        )
    )
    story.append(
        p(
            "The thesis is conservative by design. HYVE does not claim magic reconstruction. It stores real data, measures the archive, signs critical manifests, and uses mathematically bounded recovery material. When damage exceeds the recovery policy, the correct behavior is a clear failure."
        )
    )

    story.append(h1("4. Software Architecture"))
    story.append(
        p(
            "HYVE Data Core v1.0.0 is implemented in C# on .NET 8. The architecture is intentionally software-first: desktop UI, CLI, core engine, local storage layer, integrity engine, and recovery layer."
        )
    )
    story.append(
        process_table(
            [
                ("Ingestion", "Accepts files and folders, preserves relative paths, records original metadata and hashes."),
                ("Compression", "Uses Brotli before encryption to reduce stored size where possible."),
                ("Encryption", "Uses AES-256-GCM per chunk with unique nonces and authenticated tags."),
                ("Chunking", "Writes 1 MB encrypted payload units by default."),
                ("PSO compiler", "Generates entropy and frequency metadata for encrypted chunks."),
                ("Integrity", "Checks hashes, manifest signatures, index digests, PSO records, root hash, and recovery shards."),
                ("Restore", "Verifies, decrypts, decompresses, writes files, and validates original hashes."),
            ]
        )
    )
    story.append(h2("Software-first, hardware-ready"))
    story.append(
        p(
            "HYVE includes hardware abstraction interfaces but does not depend on speculative hardware. That keeps the current product testable and useful today while leaving room for future physical encoders, readers, and sensors after the software model proves itself."
        )
    )

    story.append(h1("5. Pattern Signature Objects"))
    story.append(
        p(
            "The Pattern Signature Object is HYVE's innovation layer. In v1.0.0, PSO data does not replace the encrypted chunk. It augments the archive with structural metadata that can be validated and visualized."
        )
    )
    story.append(
        branded_table(
            [
                ("Entropy score", "Measures how random-like the encrypted payload appears."),
                ("Byte distribution", "Counts byte values across the encrypted chunk."),
                ("Frequency map", "Condenses distribution into compact buckets."),
                ("Chunk hash", "Binds the PSO to the exact encrypted payload."),
            ],
            headers=("PSO field", "Purpose"),
        )
    )
    story.append(
        callout(
            "Why PSO matters",
            "Encrypted data should look random, but random-looking data can still be measured. PSO gives HYVE a safe way to reason about encrypted chunks without needing to expose original file content.",
            fill=PALE_TEAL,
        )
    )

    story.append(h1("6. Integrity and Recovery Model"))
    story.append(
        p(
            "HYVE separates detection from repair. Verification tells the user whether the archive is healthy. Doctor attempts repair using Reed-Solomon recovery shards. Restore is allowed only when the archive verifies as healthy."
        )
    )
    story.append(
        branded_table(
            [
                ("Index digest", "A deterministic SHA-256 digest over ordered SQLite records."),
                ("Chunk hash", "SHA-256 hash of each encrypted chunk payload."),
                ("Root hash", "SHA-256 digest over archive files except the database, staging files, and self-referential signatures."),
                ("Manifest signature", "HMAC-SHA256 over key configuration and integrity files."),
                ("Recovery shards", "Data and parity shards used to reconstruct chunk payloads."),
            ],
            headers=("Integrity layer", "Role"),
        )
    )
    story.append(
        p(
            "This model is intentionally conservative. If HYVE cannot prove a restore matches the original file hash, the operation fails. Silent corruption is worse than a clear failure."
        )
    )

    story.append(h1("7. Security Model"))
    story.append(
        branded_table(
            [
                ("Password KDF", "PBKDF2-SHA256 for compatibility or Argon2id for stronger memory-hard derivation."),
                ("Optional keyfile", "A second required input combined with the password before key derivation."),
                ("Encryption", "AES-256-GCM with unique nonces and per-chunk authentication tags."),
                ("Password check", "An encrypted known value validates password/keyfile correctness without storing the password."),
                ("No recovery backdoor", "Lost passwords or keyfiles cannot be recovered by HYVE."),
            ],
            headers=("Layer", "Public claim"),
        )
    )
    story.append(
        callout(
            "Responsible security claim",
            "HYVE protects archive contents using standard local cryptography. It does not replace endpoint security, operational backups, certificate-based publisher trust, or secure password management.",
            fill=PALE_GOLD,
        )
    )

    story.append(h1("8. Differentiation, Use Cases, Limits, and Roadmap"))
    story.append(
        p(
            "HYVE's differentiation is not a single algorithm. It is a practical composition of known, testable storage protections with a pattern metadata layer that can support future visualization and advisory tooling."
        )
    )
    story.append(
        branded_table(
            [
                ("Personal archives", "Local encrypted archives with verification and restore testing."),
                ("Field data packages", "Portable .hyvedata directories that can be inspected before transfer or restore."),
                ("Engineering datasets", "Structured chunked storage with reports for integrity investigations."),
                ("Education and demos", "Clear demonstrations of encryption, hashing, chunking, recovery, and restore validation."),
            ],
            headers=("Use case", "Fit"),
        )
    )
    story.append(h2("Current limits"))
    story.extend(
        bullets(
            [
                "HYVE v1.0.0 is local-first. Cloud synchronization is not included.",
                "Repair works only when enough valid Reed-Solomon shards remain.",
                "A .hyvedata core is not a substitute for having independent backups.",
                "Public installer trust requires a real code-signing certificate.",
                "No RF hardware, DNA storage, quantum storage, or AI hallucination repair is part of the current product.",
            ]
        )
    )
    story.append(h2("Forward path"))
    story.append(
        process_table(
            [
                ("Consumer polish", "Installer signing, onboarding, and user-tested restore workflows."),
                ("Visualization", "PSO dashboards and chunk health visualizations."),
                ("Cloud adapters", "Optional future storage backends without changing the core archive philosophy."),
                ("Hardware abstraction", "Simulated interfaces today; real hardware only after the software model proves itself."),
            ]
        )
    )
    story.append(
        callout(
            "Conclusion",
            "HYVE Data Core is best understood as smarter storage: a practical, verifiable, repair-aware archive engine that turns files into protected data systems.",
            fill=PALE_TEAL,
        )
    )
    return story


def main() -> None:
    OUT.mkdir(parents=True, exist_ok=True)
    tutorial = OUT / "HYVE_Data_Core_Technical_Use_and_Tutorial_Guide.pdf"
    white_paper = OUT / "HYVE_Data_Core_Public_White_Paper.pdf"
    build_pdf(tutorial, "HYVE Data Core Technical Use and Tutorial Guide", tutorial_story())
    build_pdf(white_paper, "HYVE Data Core Public White Paper", white_paper_story())
    print(tutorial)
    print(white_paper)


if __name__ == "__main__":
    main()
