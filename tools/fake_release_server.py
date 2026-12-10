#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-3.0-only
"""Fake GitHub Releases for testing the designer's self-update (docs/designer.md, "Updates").

Serves one latest release the way docs/RELEASES.md describes it:

  GET /repos/Illuminum2/MAUIDesigner/releases/latest   the release JSON (ETag, 304 on If-None-Match)
  GET /download/v<version>/release-manifest.json      the manifest, with the zip's size and SHA-256
  GET /download/v<version>/MAUIDesigner-<version>-<platform>.zip

Point a designer at it with MAUI_DESIGNER_UPDATE_URL=http://127.0.0.1:<port>/repos/Illuminum2/MAUIDesigner/releases/latest.
Every request is printed with its User-Agent and If-None-Match. python3 standard library only.

  python3 tools/fake_release_server.py --version 0.2.0 --app "/path/to/MAUI Designer.app"
  python3 tools/fake_release_server.py --version 0.2.0 --zip designer.zip --corrupt
"""

import argparse
import hashlib
import http.server
import json
import os
import subprocess
import sys
import tempfile

LATEST_PATH = "/repos/Illuminum2/MAUIDesigner/releases/latest"


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--version", required=True, help="the release's version, such as 0.2.0")
    source = parser.add_mutually_exclusive_group(required=True)
    source.add_argument("--app", help="an app bundle to zip with ditto -c -k --keepParent (macOS)")
    source.add_argument("--zip", help="the designer zip to serve as is")
    parser.add_argument("--platform", default="macos-universal", help="the zip's platform (macos-universal, win-x64)")
    parser.add_argument("--corrupt", action="store_true",
                        help="serve the zip with one byte changed, so its SHA-256 does not match the manifest")
    parser.add_argument("--host", default="127.0.0.1")
    parser.add_argument("--port", type=int, default=9480)
    args = parser.parse_args()

    zip_path = args.zip or zip_app(args.app)
    with open(zip_path, "rb") as file:
        designer = file.read()
    tag = "v" + args.version
    base = f"http://{args.host}:{args.port}/download/{tag}/"
    zip_name = f"MAUIDesigner-{args.version}-{args.platform}.zip"
    manifest = {
        "schema": 1,
        "version": args.version,
        "tag": tag,
        "publishedAt": "2026-12-11T10:00:00Z",
        "releaseNotesUrl": f"http://{args.host}:{args.port}/notes/{tag}",
        "minimumUpdaterSchema": 1,
        "assets": [{"kind": "designer", "platform": args.platform, "name": zip_name,
                    "sha256": hashlib.sha256(designer).hexdigest(), "size": len(designer)}],
    }
    served = bytearray(designer)
    if args.corrupt:
        served[len(served) // 2] ^= 0xFF
    files = {
        "release-manifest.json": (json.dumps(manifest, indent=2).encode(), "application/json"),
        zip_name: (bytes(served), "application/zip"),
    }
    release = json.dumps({
        "tag_name": tag,
        "html_url": f"http://{args.host}:{args.port}/notes/{tag}",
        "assets": [{"name": name, "browser_download_url": base + name} for name in files],
    }).encode()
    etag = '"' + hashlib.sha256(release).hexdigest()[:16] + '"'

    class Handler(http.server.BaseHTTPRequestHandler):
        def do_GET(self):
            print(f"GET {self.path} User-Agent={self.headers.get('User-Agent')!r} "
                  f"If-None-Match={self.headers.get('If-None-Match')!r}", flush=True)
            if self.path == LATEST_PATH:
                if self.headers.get("If-None-Match") == etag:
                    self.send_response(304)
                    self.send_header("ETag", etag)
                    self.end_headers()
                    return
                self.reply(release, "application/json", {"ETag": etag})
            elif self.path.startswith(f"/download/{tag}/") and self.path.rsplit("/", 1)[1] in files:
                self.reply(*files[self.path.rsplit("/", 1)[1]])
            elif self.path == f"/notes/{tag}":
                self.reply(f"Release notes of {tag}".encode(), "text/plain")
            else:
                self.send_error(404)

        def reply(self, body, content_type, headers=None):
            self.send_response(200)
            self.send_header("Content-Type", content_type)
            self.send_header("Content-Length", str(len(body)))
            for name, value in (headers or {}).items():
                self.send_header(name, value)
            self.end_headers()
            self.wfile.write(body)

        def log_message(self, *_):
            pass

    server = http.server.ThreadingHTTPServer((args.host, args.port), Handler)
    print(f"Serving {tag} ({zip_name}, {len(designer)} bytes{', corrupted' if args.corrupt else ''}) at "
          f"http://{args.host}:{args.port}{LATEST_PATH}", flush=True)
    try:
        server.serve_forever()
    except KeyboardInterrupt:
        pass


def zip_app(app):
    """Zips the bundle as release.yml does (docs/RELEASES.md, "Release assets")."""
    if not os.path.isdir(app):
        sys.exit(f"{app} is not an app bundle")
    zip_path = os.path.join(tempfile.mkdtemp(prefix="fake-release-"), "designer.zip")
    subprocess.run(["ditto", "-c", "-k", "--keepParent", app, zip_path], check=True)
    return zip_path


if __name__ == "__main__":
    main()
