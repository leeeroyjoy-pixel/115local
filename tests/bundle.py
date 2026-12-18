"""Exercise clean install, rejected input, upgrade and idempotence in an isolated directory."""
from pathlib import Path
import hashlib
import shutil
import sqlite3
import subprocess
import sys
import tempfile

root = Path(__file__).resolve().parents[1]
base = root / "packaging/base"


def digest(path):
    with path.open("rb") as f:
        return hashlib.file_digest(f, "sha256").digest()


def verify(folder):
    release = folder / "release"
    shutil.copytree(Path(sys.argv[1]).resolve(), release)
    data = folder / "data"

    def run(*args, expected=0):
        p = subprocess.run([release / "115Local.exe", *args], timeout=120)
        assert p.returncode == expected, (args, p.returncode, (folder / "logs/client.log").read_text())

    (folder / "catalog.pack").write_bytes(b"damaged")
    run("--install-base", folder, expected=1)
    assert not data.exists()
    run("--init-empty")
    wiki = data / "wiki14/wiki.db"
    cat = data / "wiki14/catalog.db"
    library = data / "library.db"
    db = sqlite3.connect(wiki)
    db.execute("attach ? as ref", (str(cat),))
    db.execute("insert into ref.works values(1,?)", ('{"mid":1,"title":"Keep","codes":["MOCK-001"]}',))
    db.execute("insert into ref.codes values('mock1',1)")
    db.execute("insert into listing values(1,'MOCK-001','',1,0)")
    db.execute("insert into search values(1,'mock1')")
    db.execute("insert into customTitle values(1,'My title')")
    db.execute("insert into resources values(1,1,'local','mock',0)")
    db.commit()
    db.close()
    before = digest(library)
    run("--install-base", base)
    assert digest(library) == before
    db = sqlite3.connect(wiki)
    db.execute("attach ? as ref", (str(cat),))
    assert db.execute("select count(*) from listing").fetchone()[0] == 121119
    assert db.execute("select count(*) from ref.works").fetchone()[0] == 119929
    assert db.execute("select v from syncState where k='archiveMode'").fetchone() == ("bundled",)
    assert db.execute("select code,v,link from listing join resources using(id) join customTitle using(id) where id=1").fetchone() == ("MOCK-001","My title","mock")
    db.close()
    after = [digest(f) for f in (library, cat, wiki)]
    run("--install-base", base)
    assert [digest(f) for f in (library, cat, wiki)] == after
    print("PASS damaged input, legacy ID collision, resources, personal title and repeat install")


if __name__ == "__main__":
    (root / "build").mkdir(exist_ok=True)
    with tempfile.TemporaryDirectory(dir=root / "build") as scratch:
        verify(Path(scratch))
