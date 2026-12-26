"""Makes an SVG picture of what a program wrote to a terminal.

    python3 tools/terminal-picture.py <file.ansi> <picture.svg> <columns> <title>

The site's pictures of the clients are made with it. Their tests leave the files, when told where:

    MAG_ACCLIENT_PICTURES=<folder> dotnet test Source/Mag-ACClient-tui.Tests --filter PictureTests
    MAG_ACCLIENT_PICTURES=<folder> dotnet test Source/Mag-ACClient-cli.Tests --filter PictureTests
    python3 tools/terminal-picture.py <folder>/terminal-client.ansi site/assets/images/terminal-client.svg 124 Mag-ACClient-tui
    python3 tools/terminal-picture.py <folder>/headless-client.ansi site/assets/images/headless-client.svg 126 Mag-ACClient-cli

Letters are text, held to the grid whatever font the reader has. Borders are drawn as lines, so that they meet.
"""
import re
import sys
from xml.sax.saxutils import escape

CELL, ROW, SIZE = 8.4, 18, 14               # a cell's width and height, and the font's size
PAD, BAR = 12, 30                           # the space around the text, and the height of the title bar
PLAIN = '#d5d3cb'
BACK = '#0c0e15'
COLORS = ['#0c0e15', '#e0564c', '#58b368', '#d9a52b', '#4a86e8', '#b57bff', '#4fc1c9', '#b9b7ae',
          '#4a4e5c', '#ff8178', '#8fdc96', '#f3cf6d', '#86b8ff', '#d3a8ff', '#8be4ea', '#ffffff']
# Which sides a line of a border goes to: up, right, down, left.
LINES = {'─': '0101', '│': '1010', '┌': '0110', '┐': '0011', '└': '1100', '┘': '1001', '├': '1110', '┤': '1011', '┬': '0111', '┴': '1101', '┼': '1111'}
LINES.update({'╭': '0110', '╮': '0011', '╰': '1100', '╯': '1001'})
DOUBLE = {'═': '0101', '║': '1010', '╔': '0110', '╗': '0011', '╚': '1100', '╝': '1001'}


def read_screen(text, columns):
    """The screen after the text: a dictionary from (row, column) to (character, color, background, bold)."""
    cells, row, column = {}, 0, 0
    color, back, bold = None, None, False

    for piece in re.finditer(r'\x1b\[([?\d;]*)([A-Za-z])|([^\x1b])', text):
        arguments, command, character = piece.groups()
        if character == '\n':
            row, column = row + 1, 0
        elif character and character != '\r':
            if column == columns:
                row, column = row + 1, 0
            cells[row, column] = (character, color, back, bold)
            column += 1
        elif command == 'H':
            row, column = (int(part) - 1 for part in arguments.split(';'))
        elif command == 'm':
            codes = [int(part or 0) for part in arguments.split(';')]
            while codes:
                one = codes.pop(0)
                if one == 0:
                    color, back, bold = None, None, False
                elif one == 1:
                    bold = True
                elif one == 38 and codes[:1] == [5]:
                    color, codes = codes[1], codes[2:]
                    if color > 15:
                        sys.exit(f'Color {color} is not one of the sixteen.')
                elif 30 <= one <= 37 or 90 <= one <= 97:
                    color = one - 30 if one < 90 else one - 82
                elif 40 <= one <= 47 or 100 <= one <= 107:
                    back = one - 40 if one < 100 else one - 92
    return cells


def draw_line(sides, x, y, double):
    """The part of a border that is in one cell."""
    cx, cy = x + CELL / 2, y + ROW / 2
    ends = [(cx, y), (x + CELL, cy), (cx, y + ROW), (x, cy)]
    lines = []
    for shift in (-1.4, 1.4) if double else (0,):
        # The inner line of a double corner is the shorter one, toward the side that its arms go to.
        dx = shift * (1 if sides[1] == '1' else -1) if sides != '0101' else 0
        dy = shift * (1 if sides[2] == '1' else -1) if sides != '1010' else 0
        for side, (ex, ey) in zip(sides, ends):
            if side == '1':
                lines.append('M%.1f %.1fL%.1f %.1f' % ((cx + dx, cy + dy, cx + dx, ey) if ex == cx else (cx + dx, cy + dy, ex, cy + dy)))
    return ''.join(lines)


def draw(cells, columns, title):
    rows = max(row for row, _ in cells) + 1
    width, height = columns * CELL + 2 * PAD, rows * ROW + 2 * PAD + BAR
    out = [f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 {width:.0f} {height:.0f}">',
           '<!-- Made by tools/terminal-picture.py from what the program wrote. -->',
           f'<rect width="{width:.0f}" height="{height:.0f}" fill="{BACK}"/><rect width="{width:.0f}" height="{BAR}" fill="#23262f"/>',
           f'<g font-family="\'Cascadia Mono\',Consolas,Menlo,\'DejaVu Sans Mono\',\'Liberation Mono\',monospace" font-size="{SIZE}">',
           f'<text x="{width / 2:.0f}" y="{BAR / 2 + 5:.0f}" fill="#b9b3a4" text-anchor="middle">{escape(title)}</text>']
    behind, borders, words = [], {}, []

    for row in range(rows):
        y = BAR + PAD + row * ROW
        for column in range(columns):
            back = cells.get((row, column), (' ', None, None, False))[2]
            if back is not None:
                behind.append(f'<rect x="{PAD + column * CELL:.1f}" y="{y}" width="{CELL + .3:.1f}" height="{ROW}" fill="{COLORS[back]}"/>')

        column = 0
        while column < columns:
            character, color, _, bold = cells.get((row, column), (' ', None, None, False))
            x = PAD + column * CELL
            ink = PLAIN if color is None else COLORS[color]
            if character in LINES or character in DOUBLE:
                double = character in DOUBLE
                borders[ink] = borders.get(ink, '') + draw_line((DOUBLE if double else LINES)[character], x, y, double)
                column += 1
            elif character == ' ':
                column += 1
            else:
                # A word at a time, stretched or squeezed to its cells.
                end = column
                while end < columns:
                    after = cells.get((row, end), (' ', None, None, False))
                    if after[0] in ' ' or after[0] in LINES or after[0] in DOUBLE or (after[1], after[3]) != (color, bold):
                        break
                    end += 1
                word = ''.join(cells[row, k][0] for k in range(column, end))
                weight = ' font-weight="bold"' if bold else ''
                words.append(f'<text x="{x:.1f}" y="{y + 13}" fill="{ink}"{weight} textLength="{len(word) * CELL:.1f}" lengthAdjust="spacingAndGlyphs">{escape(word)}</text>')
                column = end

    out += behind + [f'<path d="{lines}" stroke="{ink}" stroke-width="1.2" fill="none"/>' for ink, lines in borders.items()] + words
    return '\n'.join(out + ['</g>', '</svg>', ''])


if __name__ == '__main__':
    if len(sys.argv) != 5:
        sys.exit(__doc__)
    source, picture, width_in_cells, name = sys.argv[1], sys.argv[2], int(sys.argv[3]), sys.argv[4]
    with open(source, encoding='utf-8-sig', newline='') as file:
        screen = read_screen(file.read(), width_in_cells)
    with open(picture, 'w', encoding='utf-8', newline='\n') as file:
        file.write(draw(screen, width_in_cells, name))
