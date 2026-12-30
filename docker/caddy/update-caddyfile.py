#!/usr/bin/env python3
"""
Zero-downtime ažuriranje Caddyfile-a za BizTools OS:
- Usmjerava isključivo apex biztools.ba i www.biztools.ba na biztools-platform:8080
- Ne dira nijedan drugi servis (npr. sinteza.news, api.sinteza.news, kamate.biztools.ba, itd.).
"""
import pathlib
import re
import sys

TARGET_HOSTS = {
    "biztools.ba",
    "www.biztools.ba",
    "https://biztools.ba",
    "https://www.biztools.ba",
}


def update_caddyfile(path: pathlib.Path) -> bool:
    lines = path.read_text(encoding="utf-8").splitlines(keepends=True)

    out: list[str] = []
    depth = 0
    in_target_block = False
    saw_apex = False
    saw_www = False
    changed = False

    for line in lines:
        stripped = line.strip()
        if depth == 0 and stripped and not stripped.startswith("#") and "{" in stripped:
            header = stripped.split("{", 1)[0].strip()
            hosts = [h.strip().rstrip(",") for h in re.split(r"[\s,]+", header) if h.strip()]
            if hosts and all(h in TARGET_HOSTS for h in hosts):
                in_target_block = True
                if any(h in ("biztools.ba", "https://biztools.ba") for h in hosts):
                    saw_apex = True
                if any(h in ("www.biztools.ba", "https://www.biztools.ba") for h in hosts):
                    saw_www = True

        if in_target_block and re.match(r"^\s*reverse_proxy\s+\S+", line):
            new_line = re.sub(r"^(\s*reverse_proxy\s+)\S+(.*)$", r"\1biztools-platform:8080\2", line)
            if new_line != line:
                changed = True
                line = new_line

        out.append(line)

        code_part = line.split("#", 1)[0]
        depth += code_part.count("{") - code_part.count("}")
        if depth <= 0:
            depth = 0
            in_target_block = False

    text = "".join(out)
    if not saw_apex:
        text = (
            text.rstrip()
            + "\n\nbiztools.ba, www.biztools.ba {\n    encode gzip zstd\n    reverse_proxy biztools-platform:8080\n}\n"
        )
        changed = True
    elif not saw_www:
        text = (
            text.rstrip()
            + "\n\nwww.biztools.ba {\n    redir https://biztools.ba{uri} permanent\n}\n"
        )
        changed = True

    if changed:
        path.write_text(text, encoding="utf-8")
        print("Caddyfile ažuriran: biztools.ba / www.biztools.ba -> biztools-platform:8080.")
    else:
        print("Caddyfile već usmjerava biztools.ba i www.biztools.ba na biztools-platform:8080.")

    return changed


if __name__ == "__main__":
    if len(sys.argv) != 2:
        print("Upotreba: update-caddyfile.py <putanja-do-Caddyfile>", file=sys.stderr)
        sys.exit(2)
    update_caddyfile(pathlib.Path(sys.argv[1]))
