# Zenkei build automation.  Run `just` to list the recipes.
#
# Requires: just (https://just.systems) and the .NET 10 SDK.
# Variables below can be overridden on the command line, before the recipe name:
#   just config=Release run
#   just rid=linux-x64 package

# Recipes are single commands that work in any shell; the few that are not have
# separate [windows] / [unix] bodies.  On Windows we run them through PowerShell 7.
set windows-shell := ["pwsh.exe", "-NoLogo", "-NoProfile", "-Command"]

solution := "Zenkei.slnx"
project  := "PanoTool/PanoTool.csproj"

# Build configuration used by build / run / test.
config := "Debug"

# Runtime identifier for publish / package; defaults to the machine running just.
rid_os   := if os() == "windows" { "win" } else if os() == "macos" { "osx" } else { "linux" }
rid_arch := if arch() == "aarch64" { "arm64" } else { "x64" }
rid      := rid_os + "-" + rid_arch

# Where publish / package put their output (git-ignored).
dist := "dist"

# List the available recipes.
default:
    @just --list --unsorted

# Restore NuGet packages.
restore:
    dotnet restore {{ solution }}

# Compile the solution.
build:
    dotnet build {{ solution }} -c {{ config }}

# Build and launch the editor; extra arguments are passed to the app
# (e.g. `just run testdata/realworld/test.zkp`).
run *args:
    dotnet run --project {{ project }} -c {{ config }} -- {{ args }}

# Run the unit and headless UI tests.
test:
    dotnet test {{ solution }} -c {{ config }}

# Open a project, save a PNG of the main window, and exit.
screenshot file out="zenkei-preview.png":
    dotnet run --project {{ project }} -c {{ config }} -- "{{ file }}" --screenshot "{{ out }}"

# Export a project to a Pannellum HTML tour without opening the UI.
# Add `--tiles` after the folder to split the panoramas into multi-resolution tiles.
export file outdir *flags:
    dotnet run --project {{ project }} -c {{ config }} -- "{{ file }}" --export "{{ outdir }}" {{ flags }}

# Regenerate Assets/zenkei.ico from the artwork in art/fullIcon.
icon:
    dotnet run --project tools/icongen -- art/fullIcon PanoTool/Assets/zenkei.ico

# Rebuild Assets/IconSets from the latest Iconify bundles (needs npm and python).
# Review the diff afterwards: a set may have renamed an icon the marker library uses
# (the test suite checks every one of them).
iconsets:
    npm install --prefix tools/iconsets/.cache --ignore-scripts --no-audit --no-fund @iconify-json/fluent @iconify-json/mdi @iconify-json/tabler @iconify-json/iconoir
    python tools/iconsets/build_icon_sets.py tools/iconsets/.cache/node_modules/@iconify-json PanoTool/Assets/IconSets

# Show NuGet packages that have newer versions available.
outdated:
    dotnet list {{ project }} package --outdated

# Publish a self-contained Release build to dist/<rid>/.
publish:
    dotnet publish {{ project }} -c Release -r {{ rid }} --self-contained true -p:DebugType=none -o "{{ dist }}/{{ rid }}"

# Publish, then archive the result as dist/zenkei-<version>-<rid>.zip (tar.gz on Linux/macOS).
[windows]
package: publish
    @$v = git describe --tags --always --dirty 2>$null; if (-not $v) { $v = 'dev' }; \
    $zip = "{{ dist }}/zenkei-$v-{{ rid }}.zip"; \
    if (Test-Path $zip) { Remove-Item $zip }; \
    Compress-Archive -Path "{{ dist }}/{{ rid }}/*" -DestinationPath $zip; \
    Write-Host "Packaged $zip"

# Publish, then archive the result as dist/zenkei-<version>-<rid>.zip (tar.gz on Linux/macOS).
[unix]
package: publish
    #!/usr/bin/env sh
    set -eu
    v=$(git describe --tags --always --dirty 2>/dev/null || echo dev)
    out="{{ dist }}/zenkei-$v-{{ rid }}.tar.gz"
    rm -f "$out"
    # tar keeps the executable bit, which zip tools on Linux/macOS often drop.
    tar -czf "$out" -C "{{ dist }}/{{ rid }}" .
    echo "Packaged $out"

# Publish, then wrap the result as dist/Zenkei.app (macOS only).
# Layout: Contents/MacOS holds the whole publish output (the apphost `zenkei` plus its
# managed/native libraries and Assets/Viewer, which the app locates next to the binary),
# Contents/Resources holds the icon.  The icon is built from art/appleIcon.appiconset;
# iconutil insists on its own file names, hence the copy-and-rename loop.
# The bundle is ad-hoc signed (`-s -`): Apple Silicon refuses to run unsigned code, but
# this is NOT a Developer ID signature, so Gatekeeper will still warn on other machines.
# Override `rid` (e.g. `just rid=osx-x64 app`) to cross-package.
[macos]
app: publish
    #!/usr/bin/env sh
    set -eu
    app="{{ dist }}/Zenkei.app"
    iconset="{{ dist }}/zenkei.iconset"
    src="art/appleIcon.appiconset"

    # CFBundleVersion is whatever git says; CFBundleShortVersionString must be
    # numeric, so take it from the tag if it looks like one, else fall back to 0.0.0.
    full=$(git describe --tags --always --dirty 2>/dev/null || echo dev)
    short=$(echo "$full" | sed -E 's/^v//; s/^([0-9]+(\.[0-9]+){0,2}).*/\1/')
    case "$short" in ''|*[!0-9.]*) short=0.0.0 ;; esac

    rm -rf "$app" "$iconset"
    mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources" "$iconset"
    cp -R "{{ dist }}/{{ rid }}/." "$app/Contents/MacOS/"

    # appleIcon_16@2x.png -> icon_16x16@2x.png, appleIcon_16.png -> icon_16x16.png, ...
    for f in "$src"/appleIcon_*.png; do
        n=$(basename "$f" .png); n=${n#appleIcon_}
        base=${n%@2x}; suffix=${n#"$base"}
        cp "$f" "$iconset/icon_${base}x${base}${suffix}.png"
    done
    iconutil -c icns "$iconset" -o "$app/Contents/Resources/zenkei.icns"
    rm -rf "$iconset"

    cat > "$app/Contents/Info.plist" <<EOF
    <?xml version="1.0" encoding="UTF-8"?>
    <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
    <plist version="1.0">
    <dict>
        <key>CFBundleName</key><string>Zenkei</string>
        <key>CFBundleDisplayName</key><string>Zenkei</string>
        <key>CFBundleIdentifier</key><string>app.zenkei.editor</string>
        <key>CFBundleExecutable</key><string>zenkei</string>
        <key>CFBundleIconFile</key><string>zenkei</string>
        <key>CFBundlePackageType</key><string>APPL</string>
        <key>CFBundleShortVersionString</key><string>$short</string>
        <key>CFBundleVersion</key><string>$full</string>
        <key>LSMinimumSystemVersion</key><string>12.0</string>
        <key>NSHighResolutionCapable</key><true/>
    </dict>
    </plist>
    EOF

    codesign --force --deep -s - "$app"
    echo "Built $app"

# Build dist/Zenkei.app, then pack it into dist/zenkei-<version>-<rid>.dmg (macOS only).
# The disk image holds the app plus an /Applications shortcut, so installing is a drag.
# hdiutil ships with macOS; UDZO is a compressed read-only image.
# The app inside is only ad-hoc signed (see `app`), so this is for your own machines
# and testers; public distribution needs Developer ID signing and notarization.
[macos]
dmg: app
    #!/usr/bin/env sh
    set -eu
    v=$(git describe --tags --always --dirty 2>/dev/null || echo dev)
    out="{{ dist }}/zenkei-$v-{{ rid }}.dmg"
    stage="{{ dist }}/dmg-stage"

    rm -rf "$stage" "$out"
    mkdir -p "$stage"
    # ditto keeps the bundle's signature, permissions and symlinks intact.
    ditto "{{ dist }}/Zenkei.app" "$stage/Zenkei.app"
    ln -s /Applications "$stage/Applications"

    hdiutil create -volname "Zenkei" -srcfolder "$stage" -ov -format UDZO "$out" >/dev/null
    rm -rf "$stage"
    echo "Packaged $out"

# Remove build output and the dist/ folder.
clean: _rm-dist
    dotnet clean {{ solution }} -c Debug -v quiet
    dotnet clean {{ solution }} -c Release -v quiet

[windows]
_rm-dist:
    if (Test-Path "{{ dist }}") { Remove-Item -Recurse -Force "{{ dist }}" }

[unix]
_rm-dist:
    rm -rf "{{ dist }}"
