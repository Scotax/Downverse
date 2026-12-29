"""Package a tested, applied offline build and its matching portable build."""
from pathlib import Path
from zipfile import ZipFile, ZIP_DEFLATED, ZIP_STORED
import hashlib
import shutil

root = Path(__file__).resolve().parents[1]
build = root / 'build'
dist = root / 'release'
dist.mkdir(exist_ok=True)
def digest(path):
    with Path(path).open("rb") as f:
        return hashlib.file_digest(f,"sha256").hexdigest()

def build_zip(name,items,marker=False):
    out=dist/("Downverse-"+name+"-10.0.zip")
    with ZipFile(out,"w") as z:
        for filename,source in items.items():
            z.write(source,filename,compress_type=ZIP_STORED if source.stat().st_size>100000000 else ZIP_DEFLATED)
        if marker:
            z.writestr("Downverse.portable",b"")
    with ZipFile(out) as z:
        assert z.testzip() is None
        if marker:
            assert "Downverse.portable" in z.namelist()
        if 'Downverse.exe' in items:
            with z.open("Downverse.exe") as f:
                h=hashlib.file_digest(f,"sha256").hexdigest()
            assert h==digest(items['Downverse.exe'])
    print("Verified",out.name, out.stat().st_size)

shutil.copyfile(root/"README.md",dist/"README.txt")
common={p.relative_to(dist).as_posix():p for p in dist.glob("Third-Party-Licenses/*.txt")}
for n in ["README.txt","CHANGELOG.txt","Source-Information.txt","LICENSE.txt","Quick-Start.pdf"]:
    common[n]=dist/n
for name,exe in [("Portable-x64",build/"Portable-10.0.exe"),("Offline-x64",root/"Downverse.exe")]:
    build_zip(name,{"Downverse.exe":exe,**common},name.startswith("Portable"))
build_zip("Lite",{"Downverse-Lite.exe":build/"Downverse-Lite.exe","Install-DownverseLite.ps1":build/"Install-DownverseLite.ps1",**common})
build_zip("Link-Collector",{p.name:p for pat in ("*.js","*.html","*.json","icon*.png") for p in (root/"extension").glob(pat) if p.is_file()})
sources={p.relative_to(root).as_posix():p for mask in ("*.cs","*.xaml","*.ps1","README.md","installer/*.py","installer/*.cs","installer/*.ps1","tests/*.cs","tests/*.py","extension/*.js","extension/*.json","extension/*.html","extension/icon*.png","tests/*.js","tests/*.html","vendor/*.ps1","build/Install-DownverseLite.ps1",".gitignore",".gitattributes",".github/workflows/*.yml","docs/*.md","docs/*.png","docs/*.svg","docs/*.csv","publish/*.ps1","release/Third-Party-Licenses/*.txt","release/CHANGELOG.txt","release/LICENSE.txt","release/Source-Information.txt") for p in root.glob(mask) if p.is_file()}
build_zip("Source",sources)
files=[p for p in sorted(dist.rglob("*")) if p.is_file() and p.name!="SHA256SUMS.txt"]
(dist/"SHA256SUMS.txt").write_text("".join(digest(p)+"  "+p.relative_to(dist).as_posix()+"\n" for p in files)+digest(root/"Downverse.exe")+"  ../Downverse.exe\n",encoding="ascii")
print("Verified main executable",digest(root/"Downverse.exe"))
