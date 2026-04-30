from __future__ import annotations

from pathlib import Path
from typing import Iterable

from docx import Document
from docx.enum.section import WD_SECTION
from docx.enum.table import WD_CELL_VERTICAL_ALIGNMENT
from docx.enum.text import WD_ALIGN_PARAGRAPH
from docx.oxml import OxmlElement
from docx.oxml.ns import qn
from docx.shared import Inches, Pt, RGBColor


ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / "docs" / "public"
LOGO = ROOT / "assets" / "branding" / "hyve-data-core-icon.png"

NAVY = RGBColor(0x10, 0x20, 0x29)
TEAL = RGBColor(0x27, 0xC7, 0xB8)
GOLD = RGBColor(0xF2, 0xB8, 0x4B)
SLATE = RGBColor(0x52, 0x63, 0x6E)
LIGHT = "EEF3F4"
PALE_TEAL = "E8F7F5"
PALE_GOLD = "FFF4D7"


def shade_cell(cell, fill: str) -> None:
    tc_pr = cell._tc.get_or_add_tcPr()
    shd = tc_pr.find(qn("w:shd"))
    if shd is None:
        shd = OxmlElement("w:shd")
        tc_pr.append(shd)
    shd.set(qn("w:fill"), fill)


def set_cell_margins(cell, top=90, start=120, bottom=90, end=120) -> None:
    tc = cell._tc
    tc_pr = tc.get_or_add_tcPr()
    tc_mar = tc_pr.first_child_found_in("w:tcMar")
    if tc_mar is None:
        tc_mar = OxmlElement("w:tcMar")
        tc_pr.append(tc_mar)
    for m, v in (("top", top), ("start", start), ("bottom", bottom), ("end", end)):
        node = tc_mar.find(qn(f"w:{m}"))
        if node is None:
            node = OxmlElement(f"w:{m}")
            tc_mar.append(node)
        node.set(qn("w:w"), str(v))
        node.set(qn("w:type"), "dxa")


def set_cell_text(cell, text: str, bold: bool = False, color: RGBColor | None = None) -> None:
    cell.text = ""
    p = cell.paragraphs[0]
    p.paragraph_format.space_after = Pt(0)
    run = p.add_run(text)
    run.bold = bold
    run.font.size = Pt(9.5)
    if color is not None:
        run.font.color.rgb = color


def table_style(table, header_fill: str = "102029") -> None:
    table.style = "Table Grid"
    for row_idx, row in enumerate(table.rows):
        for cell in row.cells:
            cell.vertical_alignment = WD_CELL_VERTICAL_ALIGNMENT.CENTER
            set_cell_margins(cell)
            for paragraph in cell.paragraphs:
                paragraph.paragraph_format.space_after = Pt(0)
                for run in paragraph.runs:
                    run.font.name = "Aptos"
                    run.font.size = Pt(9.5)
        if row_idx == 0:
            for cell in row.cells:
                shade_cell(cell, header_fill)
                for paragraph in cell.paragraphs:
                    for run in paragraph.runs:
                        run.font.color.rgb = RGBColor(0xFF, 0xFF, 0xFF)
                        run.bold = True


def set_widths(table, widths: Iterable[float]) -> None:
    widths = list(widths)
    for row in table.rows:
        for idx, width in enumerate(widths):
            row.cells[idx].width = Inches(width)


def setup_doc(title: str, subject: str) -> Document:
    doc = Document()
    section = doc.sections[0]
    section.top_margin = Inches(0.62)
    section.bottom_margin = Inches(0.58)
    section.left_margin = Inches(0.72)
    section.right_margin = Inches(0.72)

    styles = doc.styles
    normal = styles["Normal"]
    normal.font.name = "Aptos"
    normal.font.size = Pt(10.25)
    normal.font.color.rgb = RGBColor(0x1C, 0x2D, 0x36)
    normal.paragraph_format.space_after = Pt(6)
    normal.paragraph_format.line_spacing = 1.08

    for name, size, color in (
        ("Title", 28, NAVY),
        ("Heading 1", 18, NAVY),
        ("Heading 2", 13.5, NAVY),
        ("Heading 3", 11.5, SLATE),
    ):
        style = styles[name]
        style.font.name = "Aptos Display" if name in ("Title", "Heading 1") else "Aptos"
        style.font.size = Pt(size)
        style.font.color.rgb = color
        style.font.bold = True
        style.paragraph_format.space_before = Pt(9 if name != "Title" else 0)
        style.paragraph_format.space_after = Pt(5)
        style.paragraph_format.keep_with_next = True

    for list_name in ("List Bullet", "List Number"):
        styles[list_name].font.name = "Aptos"
        styles[list_name].font.size = Pt(10)
        styles[list_name].paragraph_format.space_after = Pt(2)

    core = doc.core_properties
    core.title = title
    core.subject = subject
    core.author = "Anthony S. Owens / VibeSoftware Solutions"
    core.comments = "Public document generated for HYVE Data Core v1.0.0."

    footer = section.footer.paragraphs[0]
    footer.text = f"{title} | Public v1.0.0"
    footer.alignment = WD_ALIGN_PARAGRAPH.CENTER
    for run in footer.runs:
        run.font.size = Pt(8)
        run.font.color.rgb = SLATE

    return doc


def add_cover(doc: Document, title: str, subtitle: str, doc_type: str) -> None:
    for _ in range(2):
        doc.add_paragraph()
    if LOGO.exists():
        p = doc.add_paragraph()
        p.alignment = WD_ALIGN_PARAGRAPH.CENTER
        p.add_run().add_picture(str(LOGO), width=Inches(1.05))

    p = doc.add_paragraph()
    p.alignment = WD_ALIGN_PARAGRAPH.CENTER
    r = p.add_run("HYVE Data Core")
    r.bold = True
    r.font.size = Pt(14)
    r.font.color.rgb = TEAL

    title_p = doc.add_paragraph(style="Title")
    title_p.alignment = WD_ALIGN_PARAGRAPH.CENTER
    title_p.add_run(title)

    sub = doc.add_paragraph()
    sub.alignment = WD_ALIGN_PARAGRAPH.CENTER
    run = sub.add_run(subtitle)
    run.font.size = Pt(13)
    run.font.color.rgb = SLATE

    doc.add_paragraph()
    rows = [
        ("Document", doc_type),
        ("Product", "HYVE Data Core v1.0.0"),
        ("Creator", "Anthony S. Owens"),
        ("Publisher", "VibeSoftware Solutions, Wilson, NC"),
        ("Contact", "mAJIXX@VIBESOFTWARESOLUTIONS.COM"),
        ("Audience", "Public technical evaluators, operators, and partners"),
        ("Positioning", "Pattern-based encrypted storage that verifies, protects, and recovers local data"),
    ]
    meta = doc.add_table(rows=len(rows), cols=2)
    table_style(meta, header_fill="102029")
    for idx, row in enumerate(rows):
        set_cell_text(meta.rows[idx].cells[0], row[0], bold=True, color=RGBColor(0xFF, 0xFF, 0xFF) if idx == 0 else NAVY)
        set_cell_text(meta.rows[idx].cells[1], row[1], color=RGBColor(0xFF, 0xFF, 0xFF) if idx == 0 else RGBColor(0x1C, 0x2D, 0x36))
        if idx > 0:
            shade_cell(meta.rows[idx].cells[0], PALE_TEAL)
            shade_cell(meta.rows[idx].cells[1], "FFFFFF")
    set_widths(meta, [1.55, 5.75])

    doc.add_paragraph()
    callout(doc, "Reality check", "HYVE is not infinite storage. It is a local software-first storage engine designed to make encrypted archives verifiable, repairable within policy limits, and restorable with hash validation.", fill=PALE_GOLD)
    doc.add_page_break()


def add_static_toc(doc: Document, items: list[str]) -> None:
    doc.add_heading("Contents", level=1)
    for item in items:
        p = doc.add_paragraph(style="List Bullet")
        p.add_run(item)
    doc.add_page_break()


def paragraph(doc: Document, text: str) -> None:
    doc.add_paragraph(text)


def bullets(doc: Document, items: Iterable[str]) -> None:
    for item in items:
        doc.add_paragraph(item, style="List Bullet")


def numbered(doc: Document, items: Iterable[str]) -> None:
    for item in items:
        doc.add_paragraph(item, style="List Number")


def callout(doc: Document, title: str, text: str, fill: str = LIGHT) -> None:
    table = doc.add_table(rows=1, cols=1)
    cell = table.cell(0, 0)
    shade_cell(cell, fill)
    set_cell_margins(cell, top=150, start=170, bottom=150, end=170)
    p = cell.paragraphs[0]
    p.paragraph_format.space_after = Pt(2)
    r = p.add_run(title)
    r.bold = True
    r.font.color.rgb = NAVY
    r.font.size = Pt(10.5)
    p2 = cell.add_paragraph()
    p2.paragraph_format.space_after = Pt(0)
    r2 = p2.add_run(text)
    r2.font.size = Pt(9.5)
    r2.font.color.rgb = RGBColor(0x1C, 0x2D, 0x36)


def process_table(doc: Document, rows: list[tuple[str, str]]) -> None:
    table = doc.add_table(rows=1, cols=2)
    table.rows[0].cells[0].text = "Stage"
    table.rows[0].cells[1].text = "What HYVE does"
    for stage, description in rows:
        cells = table.add_row().cells
        cells[0].text = stage
        cells[1].text = description
    table_style(table)
    set_widths(table, [1.75, 5.55])


def command_block(doc: Document, lines: Iterable[str]) -> None:
    table = doc.add_table(rows=1, cols=1)
    cell = table.cell(0, 0)
    shade_cell(cell, "EFF4F5")
    set_cell_margins(cell, top=120, start=150, bottom=120, end=150)
    p = cell.paragraphs[0]
    p.paragraph_format.space_after = Pt(0)
    run = p.add_run("\n".join(lines))
    run.font.name = "Consolas"
    run.font.size = Pt(8.6)
    run.font.color.rgb = NAVY


def add_tutorial() -> Path:
    doc = setup_doc(
        "HYVE Data Core Technical Use and Tutorial Guide",
        "Public technical use guide and tutorial",
    )
    add_cover(
        doc,
        "Technical Use and Tutorial Guide",
        "How to create, verify, repair, restore, and explain HYVE Data Core archives",
        "Public Technical Guide",
    )
    add_static_toc(doc, [
        "1. What HYVE Data Core is",
        "2. Core concepts and archive layout",
        "3. First-run desktop tutorial",
        "4. CLI tutorial and repeatable tests",
        "5. Verification, Doctor repair, and restore",
        "6. Security setup: passwords, Argon2id, and keyfiles",
        "7. Corruption testing and expected outcomes",
        "8. Troubleshooting and safe-use checklist",
    ])

    doc.add_heading("1. What HYVE Data Core Is", level=1)
    paragraph(doc, "HYVE Data Core is a software-first storage engine and desktop application. It turns files into compressed, encrypted, chunked, integrity-checked .hyvedata archives with Reed-Solomon recovery shards and Pattern Signature Object metadata.")
    callout(doc, "Plain-English explanation", "A normal folder stores files. A HYVE core stores a protected data system: encrypted chunks, metadata that describes the chunks, recovery material, and integrity records that prove whether the archive is still trustworthy.", fill=PALE_TEAL)
    bullets(doc, [
        "Store smarter: compress and encrypt data before it is written as archive chunks.",
        "Verify constantly: check chunk existence, hashes, PSO consistency, recovery shards, root hash, and signed manifest state.",
        "Repair automatically: use Reed-Solomon shards when enough valid recovery material remains.",
        "Restore perfectly: validate restored file hashes against the original SHA-256 values.",
    ])

    doc.add_heading("2. Core Concepts and Archive Layout", level=1)
    process_table(doc, [
        ("Core", "A directory ending in .hyvedata that contains the archive system."),
        ("Chunk", "An encrypted AES-256-GCM payload file produced after compression."),
        ("PSO", "Pattern Signature Object metadata describing encrypted chunk structure."),
        ("Recovery shard", "Reed-Solomon data or parity material used by Doctor repair."),
        ("Signed manifest", "An HMAC-SHA256 signature over key archive configuration and integrity files."),
    ])
    doc.add_heading("Directory layout", level=2)
    command_block(doc, [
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
    ])

    doc.add_heading("3. First-Run Desktop Tutorial", level=1)
    paragraph(doc, "The desktop app is the recommended path for first-time users because it exposes the same engine through guided controls and the built-in tutorial tab.")
    numbered(doc, [
        "Launch HYVE Data Core from the installer shortcut or the release folder.",
        "Enter a core name, then enter a strong password.",
        "Choose a recovery policy. Use standard for normal use, strong or max when repair capacity matters more than archive size.",
        "Choose PBKDF2 for compatibility or Argon2id for stronger password hardening.",
        "Optionally select a keyfile. Keep this file separate from the archive and never lose it.",
        "Select Create and choose where the .hyvedata core should be created.",
        "Select Add Files or Add Folder, then wait for progress to complete.",
        "Select Verify. A healthy result means the archive currently passes integrity checks.",
        "Select Restore into an empty folder and confirm the output files open correctly.",
    ])
    callout(doc, "Do not skip restore testing", "Verification proves the archive structure is consistent. A restore test proves you can actually get the original files back with the password and keyfile you plan to keep.", fill=PALE_GOLD)

    doc.add_heading("4. CLI Tutorial and Repeatable Tests", level=1)
    paragraph(doc, "The CLI is useful for scripted testing, support reproduction, and repeatable backup workflows. Use password-stdin or password-env for safer automation.")
    command_block(doc, [
        "echo test-password | hyvedatacore create --name \"Secure Core\" --out \"./secure.hyvedata\" --password-stdin --recovery strong --kdf argon2id --keyfile \"./hyve.key\" --progress",
        "echo test-password | hyvedatacore add --core \"./secure.hyvedata\" --path \"./files\" --password-stdin --keyfile \"./hyve.key\" --progress",
        "echo test-password | hyvedatacore verify --core \"./secure.hyvedata\" --password-stdin --keyfile \"./hyve.key\" --progress",
        "echo test-password | hyvedatacore doctor --core \"./secure.hyvedata\" --password-stdin --keyfile \"./hyve.key\"",
        "echo test-password | hyvedatacore restore --core \"./secure.hyvedata\" --out \"./restore\" --password-stdin --keyfile \"./hyve.key\" --progress",
    ])
    process_table(doc, [
        ("create", "Creates the .hyvedata structure, encryption settings, recovery policy, index, root hash, and signed manifest."),
        ("add", "Hashes originals, compresses, encrypts chunks, writes PSO metadata, creates recovery shards, and verifies the result."),
        ("verify", "Checks password/keyfile authentication, manifest signature, index digest, chunks, PSO, recovery shards, and root hash."),
        ("doctor", "Attempts repair when chunks or recovery shards are missing or corrupted."),
        ("restore", "Reassembles, decrypts, decompresses, writes files, and validates restored SHA-256 hashes."),
    ])

    doc.add_heading("5. Verification, Doctor Repair, and Restore", level=1)
    process_table(doc, [
        ("Healthy", "All required checks passed. Restore testing is still recommended."),
        ("MissingChunks", "One or more encrypted chunk files are absent. Run Doctor to attempt recovery."),
        ("CorruptedChunks", "One or more chunks, PSO records, or shards do not match expected hashes. Run Doctor, then Verify again."),
        ("Unrecoverable", "The available data cannot prove or repair the archive. Preserve the damaged core and use another backup."),
    ])
    paragraph(doc, "Doctor can repair only within the selected recovery policy. For example, standard creates 4 data shards and 2 parity shards per encrypted chunk; if too many shards are lost, the chunk cannot be reconstructed.")

    doc.add_heading("6. Security Setup", level=1)
    process_table(doc, [
        ("AES-256-GCM", "Encrypts and authenticates every chunk with a unique nonce."),
        ("PBKDF2-SHA256", "Default password-based key derivation for compatibility."),
        ("Argon2id", "Stronger password hardening option with memory-cost settings."),
        ("Keyfile", "Optional second factor combined with the password during key derivation."),
        ("Signed manifests", "HMAC-SHA256 signature over core manifest, encryption settings, recovery policy, index digest, and root hash."),
    ])
    callout(doc, "Password and keyfile warning", "HYVE cannot recover a lost password or missing keyfile. If a core requires a keyfile, both the password and the exact keyfile are needed to open it.", fill=PALE_GOLD)

    doc.add_heading("7. Corruption Testing and Expected Outcomes", level=1)
    paragraph(doc, "A serious storage tool must prove failure behavior. Use a test core, not your only copy of important data.")
    numbered(doc, [
        "Create a small test folder and add it to a new HYVE core.",
        "Run Verify and confirm Healthy.",
        "Restore to a separate folder and compare the restored files to the originals.",
        "Copy the entire .hyvedata core to a safe test location.",
        "Delete or edit one chunk_*.bin file in the test copy.",
        "Run Verify. HYVE should report MissingChunks or CorruptedChunks.",
        "Run Doctor. If enough recovery shards remain, it should repair and return Healthy.",
        "Restore again and confirm the original hash matches.",
        "Repeat with excessive damage. HYVE should fail clearly rather than silently restoring bad data.",
    ])

    doc.add_heading("8. Troubleshooting and Safe-Use Checklist", level=1)
    process_table(doc, [
        ("Password authentication failed", "Check the password, password source, and keyfile path. A keyfile-protected core requires both."),
        ("Manifest signature mismatch", "Core configuration or integrity files changed. Treat the archive as unhealthy until investigated."),
        ("Index digest mismatch", "The SQLite index no longer matches the deterministic digest."),
        ("Root hash mismatch", "One or more archive files changed outside normal HYVE operations."),
        ("Restore hash mismatch", "Restored bytes did not match the original SHA-256 hash; HYVE rejects the restore."),
    ])
    bullets(doc, [
        "Keep independent backups outside the HYVE core.",
        "Run Verify after every major add operation.",
        "Run periodic restore tests.",
        "Keep keyfiles separate from the archive and back them up securely.",
        "Export inspection reports when investigating damage.",
        "Do not edit files inside a .hyvedata core manually except in controlled tests.",
    ])

    path = OUT / "HYVE_Data_Core_Technical_Use_and_Tutorial_Guide.docx"
    doc.save(path)
    return path


def add_white_paper() -> Path:
    doc = setup_doc(
        "HYVE Data Core Public White Paper",
        "Public-facing white paper",
    )
    add_cover(
        doc,
        "Public White Paper",
        "Pattern-based encrypted storage for verifiable, repair-aware local archives",
        "Public White Paper",
    )
    add_static_toc(doc, [
        "1. Executive summary",
        "2. The storage reliability problem",
        "3. HYVE design thesis",
        "4. Software architecture",
        "5. Pattern Signature Objects",
        "6. Integrity and recovery model",
        "7. Security model",
        "8. Use cases, limits, and roadmap",
    ])

    doc.add_heading("1. Executive Summary", level=1)
    paragraph(doc, "HYVE Data Core is a local storage engine that transforms files into encrypted, compressed, chunked, integrity-checked, and recovery-aware .hyvedata archives. Its purpose is not to promise infinite storage. Its purpose is to make stored data more structured, more inspectable, and more defensible against accidental damage.")
    callout(doc, "Core thesis", "The value of HYVE is the combination: encryption + compression + chunking + PSO metadata + integrity validation + recovery shards. Each layer is useful alone; together they form a stronger storage workflow.", fill=PALE_TEAL)

    doc.add_heading("2. The Storage Reliability Problem", level=1)
    paragraph(doc, "Conventional file storage often treats files as opaque payloads. A backup may exist, but users frequently discover corruption only when they try to restore. If damage is partial, many systems either fail late or provide limited information about what broke.")
    bullets(doc, [
        "Users need to know whether archived data is still intact before a crisis.",
        "Encrypted storage should still provide structural verification without exposing plaintext.",
        "Recovery behavior should be explicit: repair when possible, fail correctly when not possible.",
        "Public claims must stay grounded in measurable software behavior.",
    ])

    doc.add_heading("3. HYVE Design Thesis", level=1)
    process_table(doc, [
        ("Store smarter", "Transform files into compressed encrypted chunks plus metadata, not loose opaque files."),
        ("Verify constantly", "Make health checks a first-class operation, not an afterthought."),
        ("Repair automatically", "Use Reed-Solomon recovery shards to reconstruct damaged chunks when within policy limits."),
        ("Restore perfectly", "Validate restored bytes against original SHA-256 hashes."),
    ])

    doc.add_heading("4. Software Architecture", level=1)
    paragraph(doc, "HYVE Data Core v1.0.0 is implemented in C# on .NET 8. The architecture is intentionally software-first: desktop UI, CLI, core engine, local storage layer, integrity engine, and recovery layer.")
    process_table(doc, [
        ("Ingestion", "Accepts files and folders, preserves relative paths, records original metadata and hashes."),
        ("Compression", "Uses Brotli before encryption to reduce stored size where possible."),
        ("Encryption", "Uses AES-256-GCM per chunk with unique nonces and authenticated tags."),
        ("Chunking", "Writes 1 MB encrypted payload units by default."),
        ("PSO compiler", "Generates entropy and frequency metadata for encrypted chunks."),
        ("Integrity", "Checks hashes, manifest signatures, index digests, PSO records, root hash, and recovery shards."),
        ("Restore", "Verifies, decrypts, decompresses, writes files, and validates original hashes."),
    ])

    doc.add_heading("5. Pattern Signature Objects", level=1)
    paragraph(doc, "The Pattern Signature Object is HYVE's innovation layer. In v1.0.0, PSO data does not replace the encrypted chunk. It augments the archive with structural metadata that can be validated and visualized.")
    process_table(doc, [
        ("Entropy score", "Measures how random-like the encrypted payload appears."),
        ("Byte distribution", "Counts byte values across the encrypted chunk."),
        ("Frequency map", "Condenses distribution into compact buckets."),
        ("Chunk hash", "Binds the PSO to the exact encrypted payload."),
    ])
    callout(doc, "Why PSO matters", "Encrypted data should look random, but random-looking data can still be measured. PSO gives HYVE a safe way to reason about encrypted chunks without needing to expose original file content.", fill=PALE_TEAL)

    doc.add_heading("6. Integrity and Recovery Model", level=1)
    paragraph(doc, "HYVE separates detection from repair. Verification tells the user whether the archive is healthy. Doctor attempts repair using Reed-Solomon recovery shards. Restore is allowed only when the archive verifies as healthy.")
    process_table(doc, [
        ("Index digest", "A deterministic SHA-256 digest over ordered SQLite records."),
        ("Chunk hash", "SHA-256 hash of each encrypted chunk payload."),
        ("Root hash", "SHA-256 digest over archive files except the database, staging files, and self-referential signatures."),
        ("Manifest signature", "HMAC-SHA256 over key configuration and integrity files."),
        ("Recovery shards", "Data and parity shards used to reconstruct chunk payloads."),
    ])
    paragraph(doc, "This model is intentionally conservative. If HYVE cannot prove a restore matches the original file hash, the operation fails. Silent corruption is worse than a clear failure.")

    doc.add_heading("7. Security Model", level=1)
    process_table(doc, [
        ("Password KDF", "PBKDF2-SHA256 for compatibility or Argon2id for stronger memory-hard derivation."),
        ("Optional keyfile", "A second required input combined with the password before key derivation."),
        ("Encryption", "AES-256-GCM with unique nonces and per-chunk authentication tags."),
        ("Password check", "An encrypted known value validates password/keyfile correctness without storing the password."),
        ("No recovery backdoor", "Lost passwords or keyfiles cannot be recovered by HYVE."),
    ])
    callout(doc, "Responsible security claim", "HYVE protects archive contents using standard local cryptography. It does not replace endpoint security, operational backups, certificate-based publisher trust, or secure password management.", fill=PALE_GOLD)

    doc.add_heading("8. Use Cases, Limits, and Roadmap", level=1)
    process_table(doc, [
        ("Personal archives", "Local encrypted archives with verification and restore testing."),
        ("Field data packages", "Portable .hyvedata directories that can be inspected before transfer or restore."),
        ("Engineering datasets", "Structured chunked storage with reports for integrity investigations."),
        ("Education and demos", "Clear demonstrations of encryption, hashing, chunking, recovery, and restore validation."),
    ])
    doc.add_heading("Current limits", level=2)
    bullets(doc, [
        "HYVE v1.0.0 is local-first. Cloud synchronization is not included.",
        "Repair works only when enough valid Reed-Solomon shards remain.",
        "A .hyvedata core is not a substitute for having independent backups.",
        "Public installer trust requires a real code-signing certificate.",
        "No RF hardware, DNA storage, quantum storage, or AI hallucination repair is part of the current product.",
    ])
    doc.add_heading("Forward path", level=2)
    process_table(doc, [
        ("Consumer polish", "Installer signing, onboarding, and user-tested restore workflows."),
        ("Visualization", "PSO dashboards and chunk health visualizations."),
        ("Cloud adapters", "Optional future storage backends without changing the core archive philosophy."),
        ("Hardware abstraction", "Simulated interfaces today; real hardware only after the software model proves itself."),
    ])
    callout(doc, "Conclusion", "HYVE Data Core is best understood as smarter storage: a practical, verifiable, repair-aware archive engine that turns files into protected data systems.", fill=PALE_TEAL)

    path = OUT / "HYVE_Data_Core_Public_White_Paper.docx"
    doc.save(path)
    return path


def main() -> None:
    OUT.mkdir(parents=True, exist_ok=True)
    tutorial = add_tutorial()
    white_paper = add_white_paper()
    print(tutorial)
    print(white_paper)


if __name__ == "__main__":
    main()
