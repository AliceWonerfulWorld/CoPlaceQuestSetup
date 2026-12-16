"""Render the CoPlace Markdown source manuals to A4 PDF on macOS."""
import argparse
import json
from pathlib import Path
import re
import shutil
import subprocess
from tempfile import TemporaryDirectory

ROOT = Path(__file__).resolve().parents[1]
MANUALS = ROOT / 'docs/manuals'
NAMES = [
    '00-index', '01-pilot-manual', '02-main-manual', '03-troubleshooting', '04-analysis',
    '05-pilot-checklist', '06-main-checklist', '07-rehearsal', '08-open-decisions', '09-evaluation-plan',
]


def plain(text):
    return re.sub(r'(?<!!)\[([^\]]+)\]\([^)]+\)', r'\1', text).replace('`', '')


def parse(source):
    body = source.read_text(encoding='utf-8')
    groups = [[]]
    table = None
    for line in body.splitlines():
        if not line.startswith('|'):
            table = None
        if not line.strip() or line.startswith('<a '):
            continue
        heading = re.match(r'^(#+) (.*)', line)
        if heading and len(heading[1]) >= 2 and groups[-1]:
            groups.append([])
        group = groups[-1]
        image = re.fullmatch(r'!\[(.+)\]\((.+)\)', line)
        if image:
            groups.extend([[{'kind': 'image', 'title': image[1], 'path': str((source.parent / image[2]).resolve())}], []])
        elif line.startswith('|'):
            cells = [plain(cell.strip()) for cell in line.strip('|').split('|')]
            if all(re.fullmatch(r':?-+:?', cell) for cell in cells):
                continue
            if table is None:
                table = []
                group.append({'kind': 'table', 'rows': table})
            if table and len(table[0]) != len(cells):
                raise ValueError(f'Unequal column counts in {source.name}')
            table.append(cells)
        else:
            title = heading[2] if heading else line
            title = title.replace('- [ ] ', '□ ').replace(' [ ] ', '  □ ')
            group.append({'kind': 'h' + str(len(heading[1])) if heading else 'text', 'title': plain(title.rstrip())})
    version = re.search(r'改訂 (\d+\.\d+)', body)
    default_edition = '2026-12-10' if source.name.startswith('09_') else '暫定 0.1'
    return {'name': NAMES[int(source.name[:2])], 'edition': '暫定 ' + version[1] if version else default_edition,
            'groups': [group for group in groups if group]}


def main():
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument('numbers', nargs='*', type=int, help='manual numbers (defaults to all)')
    cli.add_argument('--output', type=Path, default=MANUALS / 'pdf')
    cli.add_argument('--previews', type=Path, help='keep PNG previews in this directory')
    args = cli.parse_args()
    numbers = args.numbers or list(range(len(NAMES)))
    if any(number not in range(len(NAMES)) for number in numbers):
        cli.error('manual number must be between 00 and 09')
    with TemporaryDirectory(prefix='coplace-manuals-') as temporary:
        tmp = Path(temporary)
        build = tmp / 'render-manuals'
        subprocess.run(['swiftc', '-module-cache-path', str(tmp / 'swift-cache'),
                        str(ROOT / 'AgentScripts/render_manuals.swift'), '-o', str(build)], check=True)
        inputs = []
        for number in dict.fromkeys(numbers):
            source, = MANUALS.glob(f'{number:02d}_*.md')
            target = tmp / f'{number:02d}.json'
            target.write_text(json.dumps(parse(source), ensure_ascii=False), encoding='utf-8')
            inputs.append(target)
        staged = tmp / 'pdf'
        staged.mkdir()
        previews = args.previews or tmp / 'preview'
        previews.mkdir(parents=True, exist_ok=True)
        subprocess.run([str(build), str(staged), str(previews), *map(str, inputs)], check=True)
        args.output.mkdir(parents=True, exist_ok=True)
        for pdf in staged.glob('*.pdf'):
            shutil.copy2(pdf, args.output / pdf.name)


if __name__ == '__main__':
    main()
