"""Prepare a compatible iOS content channel, or configure an unsigned .app."""
import argparse
import hashlib
import json
import shutil
import urllib.error
import urllib.parse
import urllib.request
from contextlib import contextmanager
from pathlib import Path
from zipfile import ZipFile

CATALOG = Path("Assets/Resources/SF2Content/Art/catalog.json")
BUNDLES = Path("Assets/StreamingAssets/SF2Content/ArtBundles")
PLAYER_BUNDLES = "Data/Raw/SF2Content/ArtBundles"
FIELDS = ("file", "sha256", "size", "unpackedSize")
MAX_MANIFEST_BYTES = 256 * 1024


def read_catalog(path):
    text = path.read_text(encoding="utf-8-sig")
    catalog = json.loads(text)
    if catalog["version"] != 3:
        raise ValueError("Expected a v3 TAR/LZ4 catalog")
    bundles = {}
    routes = []
    for bundle in catalog["bundles"]:
        file = bundle.get("file")
        routes.append({key: value for key, value in bundle.items() if key not in FIELDS[1:]})
        if file:
            if file in bundles or Path(file).name != file or "\\" in file or not file.endswith(".tar.lz4"):
                raise ValueError(f"Invalid archive name: {file}")
            record = {key: bundle[key] for key in FIELDS}
            digest = record["sha256"]
            if len(digest) != 64 or any(c not in "0123456789abcdef" for c in digest):
                raise ValueError(f"Invalid archive checksum: {file}")
            if any(type(record[key]) is not int or record[key] < 1 for key in FIELDS[2:]):
                raise ValueError(f"Invalid archive size: {file}")
            bundles[file] = record
    return hashlib.sha256(text.encode()).hexdigest(), bundles, routes


@contextmanager
def bundle_source(ipa, folder):
    if ipa is None:
        yield lambda name: (folder / name).open("rb")
        return
    with ZipFile(ipa) as archive:
        prefix = next((name.removesuffix("/Info.plist") for name in archive.namelist()
                       if name.startswith("Payload/") and name.endswith(".app/Info.plist")
                       and name.count("/") == 2), None)
        if prefix is None:
            raise ValueError("IPA has no application bundle")
        yield lambda name: archive.open(f"{prefix}/{PLAYER_BUNDLES}/{name}")


def publish(args):
    catalog_hash, _, base_routes = read_catalog(args.base_catalog)
    _, records, routes = read_catalog(args.catalog)
    if routes != base_routes:
        raise ValueError("Asset routes changed. Build a new IPA for this catalog.")
    if args.revision < 1:
        raise ValueError("Use a positive, increasing revision number")
    args.output.mkdir(parents=True)
    objects = args.output / "bundles"
    objects.mkdir()
    with bundle_source(args.ipa, args.bundles) as source:
        for name, record in records.items():
            output = objects / (record["sha256"] + ".tar.lz4")
            digest = hashlib.sha256()
            total = 0
            temporary = output.with_suffix(".tmp")
            try:
                with source(name) as incoming, temporary.open("xb") as target:
                    while chunk := incoming.read(1024 * 1024):
                        total += len(chunk)
                        digest.update(chunk)
                        target.write(chunk)
                if total != record["size"] or digest.hexdigest() != record["sha256"]:
                    raise ValueError(f"Archive differs from catalog: {name}")
                temporary.replace(output)
            finally:
                temporary.unlink(missing_ok=True)

    manifest = {"version": 1, "revision": args.revision, "catalogSha256": catalog_hash,
                "bundles": list(records.values())}
    (args.output / "manifest.json").write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")
    print(f"Prepared {len(records)} archives and manifest revision {args.revision} at {args.output}")


class NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        return None


def configure(args):
    base_url = args.base_url.strip().rstrip("/")
    deferred = list(dict.fromkeys(value for value in args.defer.replace(",", " ").split() if value))
    if not base_url:
        if deferred:
            raise ValueError("Deferring archives requires an HTTPS content URL")
        return
    url = urllib.parse.urlsplit(base_url)
    if url.scheme != "https" or not url.hostname or url.username or url.password or url.query or url.fragment:
        raise ValueError("Expected a plain HTTPS content URL")
    raw = args.app / "Data" / "Raw"
    content = args.app / PLAYER_BUNDLES
    if not content.is_dir():
        raise ValueError("Xcode app does not contain the expected StreamingAssets directory")
    files_to_remove = []
    if deferred:
        catalog_hash, baseline, _ = read_catalog(args.catalog)
        client = urllib.request.build_opener(NoRedirect)
        with client.open(base_url + "/manifest.json", timeout=15) as response:
            data = response.read(MAX_MANIFEST_BYTES + 1)
        if len(data) > MAX_MANIFEST_BYTES:
            raise ValueError("Content manifest is too large")
        manifest = json.loads(data)
        if manifest["version"] != 1 or manifest["revision"] < 1 or manifest["catalogSha256"] != catalog_hash:
            raise ValueError("Hosted manifest does not match this IPA")
        hosted = {item["file"]: item for item in manifest["bundles"]}
        for name in deferred:
            if name not in baseline or name not in hosted or hosted[name] != baseline[name]:
                raise ValueError(f"Publish the baseline archive before deferring it: {name}")
            path = content / name
            if not path.is_file() or path.stat().st_size != baseline[name]["size"]:
                raise ValueError(f"Archive is missing from the Xcode app: {name}")
            obj = base_url + "/bundles/" + baseline[name]["sha256"] + ".tar.lz4"
            with client.open(urllib.request.Request(obj, method="HEAD"), timeout=15) as response:
                if response.status != 200 or int(response.headers.get("Content-Length", "-1")) != baseline[name]["size"]:
                    raise ValueError(f"Hosted archive has the wrong size: {name}")
            files_to_remove.append(path)

    (raw / "content-update.json").write_text(json.dumps({"baseUrl": base_url}) + "\n", encoding="utf-8")
    bytes_saved = sum(path.stat().st_size for path in files_to_remove)
    for path in files_to_remove:
        path.unlink()
    print(f"Configured {base_url}; deferred {len(files_to_remove)} archives ({bytes_saved:,} bytes)")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest="command", required=True)
    prepare = commands.add_parser("prepare")
    prepare.add_argument("--output", type=Path, required=True)
    prepare.add_argument("--revision", type=int, required=True)
    prepare.add_argument("--base-catalog", type=Path, default=CATALOG)
    prepare.add_argument("--catalog", type=Path, default=CATALOG)
    prepare.add_argument("--bundles", type=Path, default=BUNDLES)
    prepare.add_argument("--ipa", type=Path)
    prepare.set_defaults(run=publish)
    app = commands.add_parser("configure-app")
    app.add_argument("--app", type=Path, required=True)
    app.add_argument("--base-url", default="")
    app.add_argument("--defer", default="")
    app.add_argument("--catalog", type=Path, default=CATALOG)
    app.set_defaults(run=configure)
    args = parser.parse_args()
    try:
        args.run(args)
    except (OSError, ValueError, KeyError) as error:
        parser.exit(1, f"{error}\n")


if __name__ == "__main__":
    main()
