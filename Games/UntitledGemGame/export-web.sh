#!/usr/bin/env bash
# Publishes the browser build (MonoGame WebGL2) to web/export/wwwroot and zips it
# for itch.io as web/beyond-the-belt-web.zip. See web/README.md.
set -euo pipefail
cd -- "$(dirname -- "${BASH_SOURCE[0]}")"

# Publishing needs the .NET wasm-tools workload. When the SDK on PATH lacks it,
# use a private SDK that has it (WEB_DOTNET_ROOT, default ~/.local/share/dotnet-wasm).
if ! dotnet workload list 2>/dev/null | grep -q '^wasm-tools'; then
  root="${WEB_DOTNET_ROOT:-$HOME/.local/share/dotnet-wasm}"
  if [[ ! -x "$root/dotnet" ]]; then
    echo "The .NET wasm-tools workload is missing. Run 'dotnet workload install wasm-tools'," >&2
    echo "or install a private SDK with it; web/README.md has the steps." >&2
    exit 1
  fi
  export DOTNET_ROOT="$root" PATH="$root:$PATH"
fi

# Start from an empty folder: file names carry a content hash, so an earlier export
# would leave its old copies behind and they would end up in the ZIP.
rm -rf web/export
dotnet publish web/UntitledGemGame.Web.csproj -c Release -o web/export "$@"

# itch.io wants index.html at the root of the ZIP and at most 1,000 files. The
# precompressed .br/.gz copies are duplicates itch does not serve, so leave them out.
python3 - web/export/wwwroot web/beyond-the-belt-web.zip <<'PY'
import os, sys, zipfile
root, target = sys.argv[1], sys.argv[2]
stored = {'.xnb', '.png', '.ogg', '.br', '.gz', '.zip'}
count = 0
with zipfile.ZipFile(target + '.tmp', 'w') as archive:
    for folder, _, names in sorted(os.walk(root)):
        for name in sorted(names):
            if name.endswith(('.br', '.gz')):
                continue
            path = os.path.join(folder, name)
            method = zipfile.ZIP_STORED if os.path.splitext(name)[1] in stored else zipfile.ZIP_DEFLATED
            archive.write(path, os.path.relpath(path, root), method)
            count += 1
os.replace(target + '.tmp', target)
print(f"{target}: {count} files, {os.path.getsize(target) / 1048576:.1f} MB")
if count > 1000:
    sys.exit("itch.io accepts at most 1,000 files in an HTML game; this build has more.")
PY
