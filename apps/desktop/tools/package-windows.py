#!/usr/bin/env python3
"""Package a self-contained win-x64 publish directory: deterministic zip, SHA256SUMS and provenance.json.

    dotnet publish apps/desktop/Goldtech.Desktop/Goldtech.Desktop.csproj -c Release -r win-x64 --self-contained true \
        -p:ContinuousIntegrationBuild=true -p:EnableWindowsTargeting=true -p:RestoreLockedMode=true -o <publish>
    python3 apps/desktop/tools/package-windows.py <publish> -o <out> [--source <checkout that was published>]
    python3 apps/desktop/tools/package-windows.py --self-check

For a build that may use a hosted API, add -p:GoldtechApprovedApiOrigins=https://host (several joined with %3B) to the
publish and give the same list, ';' separated, as --approved-origins here. It is checked against the assembly and recorded.

Publish into an empty directory: every file in it except *.pdb is shipped. gitDirty and dotnetSdk describe the machine at
packaging time, so package right after publishing. The package is UNSIGNED. Zip bytes are only comparable between machines that use the same zlib build.
"""
import argparse
import hashlib
import json
import os
import re
import subprocess
import sys
import tempfile
import zipfile

EPOCH = (1980, 1, 1, 0, 0, 0)  # earliest time a zip entry can hold


def sha256(path):
    with open(path, "rb") as f:
        return hashlib.file_digest(f, "sha256").hexdigest()


def product_version(dll):
    """ProductVersion string from the assembly's Win32 version resource (UTF-16: key, null padding, value)."""
    with open(dll, "rb") as f:
        data = f.read()
    key = "ProductVersion".encode("utf-16-le")
    at = data.find(key)
    if at < 0:
        raise SystemExit(f"{dll}: no ProductVersion resource")
    text = data[at + len(key):at + len(key) + 512].decode("utf-16-le", "replace")
    return text.lstrip("\0").split("\0", 1)[0]


def approved_origins(dll):
    """The AssemblyMetadata value the GoldtechApprovedApiOrigins build property writes, or "" when the build has none."""
    with open(dll, "rb") as f:
        data = f.read()
    key = b"GoldtechApprovedApiOrigins"
    at = data.find(bytes([len(key)]) + key)  # attribute blob: length-prefixed UTF-8 strings (ECMA-335 II.23.3)
    if at < 0:
        return ""
    at += 1 + len(key)
    size, width = data[at], 1
    if size & 0x80:
        size, width = ((size & 0x3F) << 8) | data[at + 1], 2
    return data[at + width:at + width + size].decode("utf-8")


def origin_list(baked):
    """The entries of a baked list. The app silently ignores anything but an https origin, so recording one would mislead."""
    entries = [entry.strip() for entry in baked.split(";") if entry.strip()]
    for entry in entries:
        match = re.fullmatch(r"https://(?:[\w-]+(?:\.[\w-]+)*\.?|\[[0-9a-f:.]+\])(?::(\d{1,5}))?/?", entry, re.IGNORECASE)
        if not match or int(match[1] or 0) > 65535:
            raise SystemExit(f"approved API origin '{entry}' is not https://host[:port]: the app would ignore it")
    return entries


def payload(publish):
    files = []
    for folder, dirs, names in os.walk(publish):
        for name in dirs + names:
            if os.path.islink(os.path.join(folder, name)):
                raise SystemExit(f"refusing symbolic link in publish directory: {os.path.join(folder, name)}")
        for name in names:
            if not name.lower().endswith(".pdb"):
                path = os.path.join(folder, name)
                files.append((os.path.relpath(path, publish).replace(os.sep, "/"), path))
    return sorted(files)


def package(publish, out, commit, dirty, sdk, origins=""):
    publish, out = os.path.realpath(publish), os.path.realpath(out)
    if out == publish or out.startswith(publish + os.sep):
        raise SystemExit("the output directory must be outside the publish directory")
    configs = [n for n in sorted(os.listdir(publish)) if n.endswith(".runtimeconfig.json")]
    if len(configs) != 1:
        raise SystemExit(f"expected exactly one *.runtimeconfig.json in {publish}, found {configs}")
    with open(os.path.join(publish, configs[0]), encoding="utf-8-sig") as f:
        frameworks = json.load(f).get("runtimeOptions", {}).get("includedFrameworks")
    if not frameworks:
        raise SystemExit(f"{configs[0]} has no includedFrameworks: this is not a self-contained publish")
    app = configs[0].removesuffix(".runtimeconfig.json")
    version = product_version(os.path.join(publish, app + ".dll"))
    # The SDK appends +<commit> to the version; a mismatch means the provenance would describe another build.
    built_from = version.partition("+")[2]
    if not built_from or not commit.startswith(built_from):
        raise SystemExit(f"{app}.dll was built from '{built_from or 'an unknown commit'}', but --source is at {commit}")
    baked = approved_origins(os.path.join(publish, app + ".dll"))
    if baked != origins:
        raise SystemExit(f"{app}.dll allows the API origins '{baked}', but --approved-origins is '{origins}'")
    listed = origin_list(baked)

    os.makedirs(out, exist_ok=True)
    name = f"{app}-{version.partition('+')[0]}-win-x64.zip"
    target = os.path.join(out, name)
    entries = payload(publish)
    with zipfile.ZipFile(target, "w") as archive:
        for relative, path in entries:
            info = zipfile.ZipInfo(relative, EPOCH)
            info.create_system = 3
            info.external_attr = 0o100644 << 16
            with open(path, "rb") as f:
                archive.writestr(info, f.read(), compress_type=zipfile.ZIP_DEFLATED, compresslevel=9)

    provenance = {
        "package": name,
        "packageSha256": sha256(target),
        "files": len(entries),
        "gitCommit": commit,
        "gitDirty": dirty,
        "dotnetSdk": sdk,
        "includedFrameworks": {f["name"]: f["version"] for f in frameworks},
        "productVersion": version,
        "approvedApiOrigins": listed,
        "signature": "unsigned",
    }
    record = os.path.join(out, "provenance.json")
    with open(record, "w", encoding="utf-8", newline="\n") as f:
        json.dump(provenance, f, indent=2)
        f.write("\n")
    with open(os.path.join(out, "SHA256SUMS"), "w", encoding="ascii", newline="\n") as f:
        f.write(f"{provenance['packageSha256']}  {name}\n{sha256(record)}  provenance.json\n")
    return provenance


def self_check():
    with tempfile.TemporaryDirectory() as root:
        publish = os.path.join(root, "publish")
        os.makedirs(os.path.join(publish, "sub"))

        def write(relative, data):
            with open(os.path.join(publish, relative), "wb") as f:
                f.write(data)

        write("App.dll", b"MZ" + "ProductVersion\0\x001.2.3+abc123\0".encode("utf-16-le"))
        write("App.pdb", b"symbols")
        write(os.path.join("sub", "b.txt"), b"b")
        config = {"runtimeOptions": {"includedFrameworks": [{"name": "Microsoft.NETCore.App", "version": "10.0.0"}]}}
        write("App.runtimeconfig.json", json.dumps(config).encode())

        first = package(publish, os.path.join(root, "one"), "abc123def", False, "10.0.0")
        os.utime(os.path.join(publish, "App.dll"), (0, 0))
        os.chmod(os.path.join(publish, "App.dll"), 0o755)
        second = package(publish, os.path.join(root, "two"), "abc123def", False, "10.0.0")
        assert first["packageSha256"] == second["packageSha256"], "zip depends on file times or permissions"
        assert first["productVersion"] == "1.2.3+abc123" and first["signature"] == "unsigned"
        with zipfile.ZipFile(os.path.join(root, "one", first["package"])) as archive:
            assert archive.namelist() == ["App.dll", "App.runtimeconfig.json", "sub/b.txt"], archive.namelist()

        def refused(commit, origins=""):
            try:
                package(publish, os.path.join(root, "bad"), commit, False, "10.0.0", origins)
            except SystemExit:
                return True
            return False

        assert first["approvedApiOrigins"] == [], "origins reported for a build that has none"
        listed = "https://a.example.test/; https://b.example.test:8443;https://[::1]:7443"
        assert refused("abc123def", listed), "origins that are not in the build were recorded"

        def bake(origins):
            write("App.dll", b"MZ" + "ProductVersion\0\x001.2.3+abc123\0".encode("utf-16-le")
                  + b"\x01\x00\x1aGoldtechApprovedApiOrigins" + bytes([len(origins)]) + origins.encode() + b"\x00\x00")

        for ignored in ("https://a.example.test/api", "http://a.example.test", "https://user@a.example.test",
                        "https://a.example.test?x=1", "https://a.example.test#x", "a.example.test",
                        "https://a.example.test:70000", "https://a.example.test\\api"):
            bake(f"https://b.example.test;{ignored}")
            assert refused("abc123def", f"https://b.example.test;{ignored}"), f"the app ignores {ignored}, yet it was recorded"
        bake(listed)
        third = package(publish, os.path.join(root, "three"), "abc123def", False, "10.0.0", listed)
        assert third["approvedApiOrigins"] == ["https://a.example.test/", "https://b.example.test:8443", "https://[::1]:7443"]
        assert refused("abc123def"), "a build with approved origins was packaged without naming them"
        assert refused("ffff"), "a build from another commit was accepted"
        write("App.dll", b"MZ" + "ProductVersion\0\x001.2.3\0".encode("utf-16-le"))
        assert refused("abc123def"), "a build that records no commit was accepted"
        write("App.runtimeconfig.json", b'{"runtimeOptions":{}}')
        assert refused("abc123def"), "a framework-dependent publish was accepted"
    print("self-check OK")


def main():
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("publish", nargs="?", help="published app directory")
    parser.add_argument("-o", "--out", help="output directory")
    parser.add_argument("--source", default=os.path.dirname(os.path.abspath(__file__)), help="git checkout the app was published from")
    parser.add_argument("--approved-origins", default="",
                        help="the GoldtechApprovedApiOrigins value given to dotnet publish, ';' separated; must match the build")
    parser.add_argument("--self-check", action="store_true")
    args = parser.parse_args()
    if args.self_check:
        return self_check()
    if not args.publish or not args.out:
        parser.error("publish directory and --out are required")

    def run(*command):
        return subprocess.run(command, cwd=args.source, check=True, capture_output=True, text=True).stdout.strip()

    result = package(args.publish, args.out, run("git", "rev-parse", "HEAD"), bool(run("git", "status", "--porcelain")), run("dotnet", "--version"), args.approved_origins)
    print(json.dumps(result, indent=2))


if __name__ == "__main__":
    sys.exit(main())
