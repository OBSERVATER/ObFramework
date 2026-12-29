"""Check the release archives before uploading or publishing any package."""

import sys
from pathlib import Path, PurePosixPath
from xml.etree import ElementTree as ET
from zipfile import ZipFile

ROOT = Path(__file__).resolve().parents[2]
CORE = "ObFramework.Plugins.Core"
CLI = "ObFramework.Cli"
UNREAL = "ObFramework.UnrealSharp"
TOOL_DIR = "tools/net8.0/any/"
ANALYZER = "analyzers/dotnet/cs/ObFramework.Generator"

# Every DLL shipped by a runtime package is part of its distribution contract.
ASSEMBLIES = {
    "ObFramework": {"lib/netstandard2.1/ObFramework.dll", ANALYZER + ".dll"},
    CORE: {"lib/netstandard2.1/ObFramework.Plugins.Core.dll"},
    "ObFramework.Unity": {
        "lib/netstandard2.1/ObFramework.Plugins.Unity.dll",
        "lib/netstandard2.1/ObFramework.Adapter.Unity.dll",
        ANALYZER + ".Unity.dll",
    },
    "ObFramework.Godot": {
        "lib/net8.0/ObFramework.Plugins.Godot.dll",
        "lib/net8.0/ObFramework.Adapter.Godot.dll",
        ANALYZER + ".Godot.dll",
    },
    UNREAL: {ANALYZER + ".UnrealSharp.dll"},
    # GAS table export and the editor communication protocol both use Plugins.Core.
    CLI: {TOOL_DIR + name + ".dll" for name in ("ObFramework", CORE, CLI)},
}


def check_set(label, actual, expected):
    if actual != expected:
        raise SystemExit(f"{label}: missing {sorted(expected - actual)}, unexpected {sorted(actual - expected)}")


def expected_dependencies(package, version):
    if package == "ObFramework":
        project = ET.parse(ROOT / "Framework/ObFramework.csproj")
        return {(ref.get("Include"), ref.get("Version")) for ref in project.iter("PackageReference")
                if ref.get("PrivateAssets", ref.findtext("PrivateAssets")) != "all"}
    if package == CLI:
        return set()
    if package == CORE:
        return {("ObFramework", version)}
    return {(CORE, f"[{version}]" if package == UNREAL else version)}


def check_unreal(files):
    expected = set()
    for source, target, folders in (
        ("ObFramework.Adapter.UnrealSharp", "adapter", ("Core", "Diagnostics")),
        ("Plugins/UnrealSharp", "adapter/Plugins", ("Resource", "UI")),
    ):
        base = ROOT / source
        for folder in folders:
            expected.update(f"{target}/{path.relative_to(base).as_posix()}"
                            for path in (base / folder).rglob("*.cs"))
    check_set("UnrealSharp sources", {f for f in files if f.lower().endswith(".cs")}, expected)
    support = {"lib/net10.0/_._"}
    support.update("buildTransitive/net10.0/ObFramework" + suffix for suffix in (
        ".LoadOrder.json", ".Game.LoadOrder.json", ".Runtime.LoadOrder.json",
        ".deps.json", ".Plugins.Core.deps.json", ".UnrealSharp.targets"))
    check_set("UnrealSharp weaving support", files & support, support)


def verify(archive, package, version):
    files = set(archive.namelist())
    if len(files) != len(archive.namelist()):
        raise SystemExit(f"{package}: duplicate ZIP entries")
    check_set(f"{package} manifest", {f for f in files if f.endswith(".nuspec")}, {package + ".nuspec"})
    metadata = ET.fromstring(archive.read(package + ".nuspec")).find("{*}metadata")
    if metadata.findtext("{*}id") != package or metadata.findtext("{*}version") != version:
        raise SystemExit(f"{package}: nuspec identity does not match release {version}")
    dependencies = {(dep.attrib["id"], dep.attrib["version"]) for dep in metadata.iterfind(".//{*}dependency")}
    forbidden_dependencies = {name for name, _ in dependencies
                              if name.lower().startswith(("obframework.adapter", "obframework.generator"))}
    check_set(f"{package} forbidden dependencies", forbidden_dependencies, set())
    check_set(f"{package} dependencies", dependencies, expected_dependencies(package, version))

    # UnrealSharp's exact source set is checked separately against the runtime projects.
    forbidden_suffixes = (".asmdef", ".asmref", ".gd", ".gdextension", ".uplugin", ".tgz", ".zip")
    if package != UNREAL:
        forbidden_suffixes += (".cs",)
    unexpected = {f for f in files if f.lower().endswith(forbidden_suffixes)
                  or PurePosixPath(f).name.lower() in ("plugin.cfg", "package.json")}
    check_set(f"{package} editor or source files", unexpected, set())

    dlls = {name for name in files if name.lower().endswith(".dll")}
    if package == CLI:
        if metadata.find(".//{*}packageType[@name='DotnetTool']") is None:
            raise SystemExit(f"{CLI}: expected a .NET tool")
        settings = ET.fromstring(archive.read(TOOL_DIR + "DotnetToolSettings.xml"))
        if settings.find(".//Command[@Name='ob'][@EntryPoint='ObFramework.Cli.dll']") is None:
            raise SystemExit(f"{CLI}: missing ob tool command")
        # The tool also carries third-party runtime dependencies under tools/.
        dlls = {f for f in dlls if not f.startswith(TOOL_DIR) or
                PurePosixPath(f).name.lower().startswith(("obframework", "godotsharp", "unrealsharp", "unityengine"))}
    check_set(f"{package} assemblies", dlls, ASSEMBLIES[package])
    if package == UNREAL:
        check_unreal(files)


if __name__ == "__main__":
    if len(sys.argv) != 3:
        raise SystemExit("Usage: python verify-packages.py <package-directory> <version>")
    directory, version = Path(sys.argv[1]), sys.argv[2]
    packages = {f"{name}.{version}.nupkg": name for name in ASSEMBLIES}
    check_set("Release archives", {path.name for path in directory.glob("*.nupkg")}, set(packages))
    for filename, name in packages.items():
        with ZipFile(directory / filename) as archive:
            verify(archive, name, version)
        print(f"Verified {filename}")
