"""Export a reviewed public reference snapshot. Never package a user's data directory."""
import hashlib
import json
from pathlib import Path
import sqlite3
import sys
import tempfile
import zipfile

# Rebuild each database from scratch. No old SQLite pages, local links or sync history.
TABLES = {
    "catalog": ["works", "codes", "avatars", "aliases"],
    "wiki": ["listing", "search", "supplement", "posts", "facets", "pending"]
}
ROOT = Path(__file__).resolve().parents[1]


def export(source, out, kind):
    db = sqlite3.connect(out / (kind + ".db"), uri=True)
    try:
        db.execute("attach ? as src", ((source / "wiki14" / (kind + ".db")).as_uri() + "?mode=ro",))
        db.execute("begin")
        if kind == "wiki":
            if db.execute("select count(*) from src.customTitle").fetchone()[0]:
                raise ValueError("Refusing a catalogue with user-edited titles")
            if db.execute("select count(*) from src.listing").fetchone()[0] < 121118:
                raise ValueError("Incomplete catalogue")
            db.execute("pragma main.user_version=2")
        # Use the application's schema instead of copying arbitrary schema objects.
        schema = (ROOT / "src" / (kind + ".sql")).read_text(encoding="utf8")
        for sql in schema.split(";"):
            if sql.strip() and not sql.strip().lower().startswith("create index"):
                db.execute(sql)
        for table in TABLES[kind]:
            columns = "id,code,published,0,extra" if table == "listing" else "*"
            db.execute(f"insert into main.{table} select {columns} from src.{table} order by rowid")
        if kind == "wiki":
            db.execute("delete from syncState")
        db.commit()
        if db.execute("pragma main.quick_check").fetchall() != [("ok",)]:
            raise ValueError(kind)
    finally:
        db.close()


def build(source):
    dest = ROOT / "packaging/base"
    dest.mkdir(exist_ok=True)
    hashes = {}
    with tempfile.TemporaryDirectory(dir=dest) as folder:
        temp = Path(folder)
        for kind in TABLES:
            export(source, temp, kind)
            name = kind + ".pack"
            with zipfile.ZipFile(temp / name, "w", zipfile.ZIP_DEFLATED) as archive:
                path = temp / (kind + ".db")
                entry = zipfile.ZipInfo(path.name)
                entry.compress_type = zipfile.ZIP_DEFLATED
                with path.open("rb") as src, archive.open(entry, "w") as target:
                    while chunk := src.read(1024 * 1024):
                        target.write(chunk)
                if kind == "catalog":
                    makers = json.loads((source / "makers.json").read_text(encoding="utf-8-sig"))
                    archive.writestr(zipfile.ZipInfo("makers.json"), json.dumps(makers, sort_keys=True))
            with (temp / name).open("rb") as f:
                hashes[name] = hashlib.file_digest(f, "sha256").hexdigest()
        with (temp / "catalog.pack").open("rb") as f:
            for suffix in ("001", "002"):
                block = f.read(40 * 1024 * 1024)
                if not block:
                    raise ValueError("Unexpected catalogue size")
                (temp / ("catalog.pack." + suffix)).write_bytes(block)
            if f.read(1):
                raise ValueError("Catalogue needs more than two parts")
        for name in [*hashes, "catalog.pack.001", "catalog.pack.002"]:
            (temp / name).replace(dest / name)
        (ROOT / "src/base.json").write_text(json.dumps(hashes, indent=2) + "\n", encoding="ascii")
        print(hashes)


if __name__ == "__main__":
    build(Path(sys.argv[1]).resolve())
