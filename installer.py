"""Build a single per-user MSI with 64-bit CPython 3.11 or 3.12 on Windows."""
import hashlib
import os
from pathlib import Path
import subprocess
import tempfile
import uuid
import msilib as m
from msilib import schema, sequence

ROOT = Path(__file__).resolve().parent
VERSION = "3.3.1"
NAME = "Event Horizon"
UPGRADE = "{1219D112-4338-49B4-A1A7-D414D25BD1BE}"
COMPONENT = "{5F890051-1032-4452-89A6-FA8CD949AF22}"
OUT = ROOT / "dist" / "EventHorizon-Setup-x64.msi"
EXE = ROOT / "EventHorizon.exe"


def package(path):
    if not m.AMD64:
        raise RuntimeError("Use an x64 Python interpreter")
    product = "{" + str(uuid.uuid5(uuid.UUID(UPGRADE), VERSION)).upper() + "}"
    db = m.init_database(str(path), schema, NAME, product, VERSION, "Event Horizon contributors")
    info = db.GetSummaryInformation(4)
    info.SetProperty(m.PID_WORDCOUNT, 10)  # compressed, limited user
    info.SetProperty(m.PID_PAGECOUNT, 500)
    info.Persist()
    def add(table, *rows):
        m.add_data(db, table, list(rows))
    add("Property", ("UpgradeCode", UPGRADE), ("INSTALLLEVEL", "1"),
        ("ARPNOMODIFY", "1"), ("ARPPRODUCTICON", "Horizon.ico"),
        ("SecureCustomProperties", "OLDPRODUCTS;NEWERPRODUCT"))
    add("Upgrade", (UPGRADE, None, VERSION, None, 0, None, "OLDPRODUCTS"),
        (UPGRADE, VERSION, None, None, 2, None, "NEWERPRODUCT"))
    add("LaunchCondition", ("VersionNT64", "Windows x64 is required."),
        ("Installed OR NOT NEWERPRODUCT", "A newer version is already installed."))
    add("Directory", ("TARGETDIR", None, "SourceDir"),
        ("LocalAppDataFolder", "TARGETDIR", "."),
        ("UserPrograms", "LocalAppDataFolder", "Programs"),
        ("INSTALLDIR", "UserPrograms", "EVHORIZ|EventHorizon"),
        ("ProgramMenuFolder", "TARGETDIR", "."),
        ("DesktopFolder", "TARGETDIR", "."))
    add("Feature", ("DesktopPet", None, NAME, "Black hole keyboard companion", 1, 1, "INSTALLDIR", 0))
    add("Component", ("Pet", COMPONENT, "INSTALLDIR", 260, None, "InstalledVersion"))
    add("Registry", ("InstalledVersion", 1, r"Software\EventHorizon\DesktopPet", "Version", VERSION, "Pet"))
    add("FeatureComponents", ("DesktopPet", "Pet"))
    add("Icon", ("Horizon.ico", m.Binary(str(ROOT / "horizon.ico"))))
    add("File", ("PetExe", "Pet", "HORIZON.EXE|EventHorizon.exe", EXE.stat().st_size, None, None, 512, 1))
    for key, location in (("MenuLink", "ProgramMenuFolder"), ("DesktopLink", "DesktopFolder")):
        add("Shortcut", (key, location, "EVHORIZ|Event Horizon", "Pet", "[#PetExe]", None,
                         "Event Horizon keyboard companion", None, "Horizon.ico", 0, 1, "INSTALLDIR"))
    for table in ("InstallUISequence", "InstallExecuteSequence", "AdminUISequence", "AdminExecuteSequence"):
        rows = []
        for action, condition, num in getattr(sequence, table):
            if num < 0:
                continue
            if action == "RemoveExistingProducts":
                num = 1510
            elif action == "LaunchConditions":
                num = 300
            rows.append((action, condition, num))
        add(table, *rows)
    cab = m.CAB("payload.cab")
    cab.append(str(EXE), EXE.name, "PetExe")
    cab.commit(db)
    db.Commit()


def verify(path, folder):
    # Administrative extraction creates a source image only, no product registration.
    target = folder / "image"
    target.mkdir()
    log = folder / "extract.log"
    result = subprocess.run([str(Path(os.environ["WINDIR"]) / "System32" / "msiexec.exe"),
        "/a", str(path), "/qn", "/norestart", "TARGETDIR=" + str(target), "/L*v", str(log)],
        creationflags=subprocess.CREATE_NO_WINDOW, timeout=90)
    if result.returncode:
        tail = log.read_text(encoding="utf-16", errors="replace") if log.exists() else ""
        lines = [s for s in tail.splitlines() if "error" in s.lower() or "Return value 3" in s]
        raise RuntimeError("MSI extraction error %s %s" % (result.returncode, lines[-6:]))
    files = list(target.rglob("*.exe"))
    if len(files) != 1 or files[0].name != EXE.name or files[0].read_bytes() != EXE.read_bytes():
        raise RuntimeError("Installed file differs from the tested program")
    print("Administrative image verified", files[0].name, hashlib.sha256(EXE.read_bytes()).hexdigest())


if __name__ == "__main__":
    OUT.parent.mkdir(exist_ok=True)
    with tempfile.TemporaryDirectory(prefix="horizon-msi-", dir=OUT.parent) as temp:
        folder = Path(temp)
        source = folder / OUT.name
        package(source)
        verify(source, folder)
        os.replace(source, OUT)
    print(OUT, OUT.stat().st_size, hashlib.sha256(OUT.read_bytes()).hexdigest())
