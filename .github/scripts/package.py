"""
Packages a built Dalamud plugin for release.

Produces, in --out-dir:
  latest.zip  - the plugin as Dalamud installs it (DLL + manifest JSON at the zip root)
  repo.json   - a custom plugin repository feed pointing at this release's latest.zip

Usage:
  python package.py --name XIVChatHub --version 0.1.12.0 --build-dir XIVChatHub/bin/Release \
                    --manifest XIVChatHub/XIVChatHub.json --repo Wyse2011/XIVChatHub --tag v0.1.12.0 \
                    --out-dir dist
"""
import argparse
import json
import os
import time
import zipfile

# Dalamud provides these itself; never ship them in the plugin zip.
PROVIDED_BY_DALAMUD = {
    "Dalamud", "Dalamud.Bindings.ImGui", "FFXIVClientStructs", "InteropGenerator.Runtime",
    "Lumina", "Lumina.Excel", "Newtonsoft.Json",
}


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--name", required=True)
    ap.add_argument("--version", required=True)
    ap.add_argument("--build-dir", required=True)
    ap.add_argument("--manifest", required=True)
    ap.add_argument("--repo", required=True, help="owner/name on GitHub")
    ap.add_argument("--tag", required=True)
    ap.add_argument("--out-dir", required=True)
    args = ap.parse_args()

    with open(args.manifest, encoding="utf-8-sig") as f:
        manifest = json.load(f)
    manifest["AssemblyVersion"] = args.version
    manifest.setdefault("RepoUrl", f"https://github.com/{args.repo}")

    os.makedirs(args.out_dir, exist_ok=True)

    # --- latest.zip -------------------------------------------------------------------
    zip_path = os.path.join(args.out_dir, "latest.zip")
    added = []
    with zipfile.ZipFile(zip_path, "w", zipfile.ZIP_DEFLATED) as z:
        for fn in sorted(os.listdir(args.build_dir)):
            full = os.path.join(args.build_dir, fn)
            stem, ext = os.path.splitext(fn)
            if not os.path.isfile(full):
                continue
            if ext.lower() not in (".dll", ".pdb"):
                continue
            if stem in PROVIDED_BY_DALAMUD:
                continue
            z.write(full, fn)
            added.append(fn)
        z.writestr(f"{args.name}.json", json.dumps(manifest, indent=2))
        added.append(f"{args.name}.json")

    if f"{args.name}.dll" not in added:
        raise SystemExit(f"{args.name}.dll not found in {args.build_dir}")

    # --- repo.json --------------------------------------------------------------------
    download = f"https://github.com/{args.repo}/releases/download/{args.tag}/latest.zip"
    entry = dict(manifest)
    entry.update({
        "DownloadLinkInstall": download,
        "DownloadLinkUpdate": download,
        "DownloadLinkTesting": download,
        "TestingAssemblyVersion": args.version,
        "IsTestingExclusive": False,
        "LastUpdate": int(time.time()),
        "DownloadCount": 0,
        "AcceptsFeedback": False,
    })
    with open(os.path.join(args.out_dir, "repo.json"), "w", encoding="utf-8") as f:
        json.dump([entry], f, indent=2)

    print(f"Packaged {args.name} {args.version}: {', '.join(added)}")


if __name__ == "__main__":
    main()
