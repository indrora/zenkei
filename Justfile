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
