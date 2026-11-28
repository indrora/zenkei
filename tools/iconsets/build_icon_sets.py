#!/usr/bin/env python3
"""Condense Iconify icon bundles into the compact files the editor embeds.

Usage:
    python build_icon_sets.py <node_modules/@iconify-json> <PanoTool/Assets/IconSets>

Input:  the unpacked npm packages @iconify-json/{fluent,mdi,tabler,iconoir}
        (see the `iconsets` recipe in the Justfile for how they are fetched).
Output: one <id>.json.gz per set, plus NOTICE.md crediting each set.

Each output file is gzip-compressed JSON:

    {
      "id": "tabler", "name": "Tabler Icons", "version": "3.52.0",
      "author": "…", "license": "MIT", "url": "https://…",
      "size": 24,                      # every icon is drawn on a size × size grid
      "icons":   { "<name>": "<svg body>", … },
      "aliases": { "<other name>": "<name>", … }
    }

Only what the editor needs is kept: icon bodies on one square grid, and plain
alternative names.  For Fluent that means the 24 px "regular" and "filled" drawings
only (the bundle also carries seven other sizes of each icon); an icon Fluent only
draws at 20 px is kept too, scaled up to the 24 px grid and listed under the 24 px name
it would have had, so every Fluent icon can be found the same way.

The bundles are data.  This script parses JSON and writes JSON; it runs nothing from
the packages.
"""
import gzip
import json
import sys
from pathlib import Path

# id → (package directory, keep(name) → bool).  The id is what the editor calls the
# set; "mdi" is the community Material Design Icons set the Material theme has
# always used.
SETS = {
    "fluent":  ("fluent",  lambda n: n.endswith("-24-regular") or n.endswith("-24-filled")),
    "mdi":     ("mdi",     lambda n: True),
    "tabler":  ("tabler",  lambda n: True),
    "iconoir": ("iconoir", lambda n: True),
}


def build(source: Path, set_id: str, package: str, keep) -> dict:
    data = json.loads((source / package / "icons.json").read_text(encoding="utf-8"))
    info = json.loads((source / package / "info.json").read_text(encoding="utf-8"))
    pkg  = json.loads((source / package / "package.json").read_text(encoding="utf-8"))

    default_w = data.get("width", 16)
    default_h = data.get("height", 16)

    icons = {}
    skipped = []
    size = None
    for name, icon in sorted(data["icons"].items()):
        if not keep(name):
            continue
        w = icon.get("width", default_w)
        h = icon.get("height", default_h)
        # Offsets and non-square icons would need per-icon geometry.  They are rare
        # slips in the source sets (one Fluent icon is 24 x 25), so leave those out
        # rather than draw them wrong.
        if w != h or icon.get("left", 0) or icon.get("top", 0):
            skipped.append(f"{name} ({w}x{h})")
            continue
        if size is None:
            size = w
        elif size != w:
            skipped.append(f"{name} ({w}px, not {size}px)")
            continue
        icons[name] = icon["body"]
    if skipped:
        print(f"{set_id}: left out {len(skipped)} odd-sized icon(s): {', '.join(skipped[:5])}")

    if set_id == "fluent":
        # Icons that exist at 20 px but not at 24 px: scale the drawing by 24/20.
        scaled = 0
        for name, icon in sorted(data["icons"].items()):
            for style in ("regular", "filled"):
                suffix = f"-20-{style}"
                if not name.endswith(suffix):
                    continue
                as24 = name[: -len(suffix)] + f"-24-{style}"
                if as24 in icons or as24 in data["icons"]:
                    continue
                if icon.get("width", default_w) != 20 or icon.get("height", default_h) != 20:
                    continue
                icons[as24] = f'<g transform="scale(1.2)">{icon["body"]}</g>'
                scaled += 1
        icons = dict(sorted(icons.items()))
        print(f"{set_id}: added {scaled} icon(s) that only exist at 20 px, scaled to 24")

    # An alias is only kept when it is a plain second name (no flip or rotation) for an
    # icon that is kept.
    aliases = {}
    for name, alias in sorted(data.get("aliases", {}).items()):
        parent = alias.get("parent")
        if set(alias) == {"parent"} and parent in icons and keep(name) and name not in icons:
            aliases[name] = parent

    author  = info.get("author", {})
    license = info.get("license", {})
    return {
        "id": set_id,
        "name": info.get("name", set_id),
        "version": info.get("version") or pkg.get("version", ""),
        "bundle": f"{pkg.get('name', package)} {pkg.get('version', '')}".strip(),
        "author": author.get("name", ""),
        "license": license.get("spdx") or license.get("title", ""),
        "licenseUrl": license.get("url", ""),
        "url": author.get("url", ""),
        "size": size or default_h,
        "icons": icons,
        "aliases": aliases,
    }


def main() -> None:
    if len(sys.argv) != 3:
        raise SystemExit(__doc__)
    source, target = Path(sys.argv[1]), Path(sys.argv[2])
    target.mkdir(parents=True, exist_ok=True)

    notice = [
        "# Icon sets",
        "",
        "The files in this folder are condensed copies of third-party icon sets, taken from",
        "the Iconify bundles of the same name (`@iconify-json/*` on npm) by",
        "`tools/iconsets/build_icon_sets.py`.  Each set remains under its own licence.",
        "",
        "| File | Icon set | Version | Author | Licence | Icons |",
        "|---|---|---|---|---|---|",
    ]
    for set_id, (package, keep) in SETS.items():
        result = build(source, set_id, package, keep)
        raw = json.dumps(result, ensure_ascii=False, separators=(",", ":"), sort_keys=True).encode("utf-8")
        out = target / f"{set_id}.json.gz"
        # mtime=0 and a fixed name keep the output byte-identical between runs.
        with open(out, "wb") as handle:
            with gzip.GzipFile(filename="", mode="wb", fileobj=handle, compresslevel=9, mtime=0) as zipped:
                zipped.write(raw)
        print(f"{set_id}: {len(result['icons'])} icons, {len(result['aliases'])} aliases, "
              f"{len(raw) // 1024} KB -> {out.stat().st_size // 1024} KB")
        notice.append(
            f"| `{set_id}.json.gz` | [{result['name']}]({result['url']}) | {result['version'] or '—'} "
            f"| {result['author']} | [{result['license']}]({result['licenseUrl']}) | {len(result['icons'])} |")

    notice += ["", "Source bundles: " + ", ".join(f"`@iconify-json/{p}`" for p, _ in SETS.values()) + ".", ""]
    (target / "NOTICE.md").write_text("\n".join(notice), encoding="utf-8", newline="\n")


if __name__ == "__main__":
    main()
