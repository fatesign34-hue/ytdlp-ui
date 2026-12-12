#!/usr/bin/env python3
"""Build a multi-resolution Windows ICO from the transparent project icon PNG."""

from __future__ import annotations

import argparse
from pathlib import Path

from PIL import Image


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--input", required=True, type=Path)
    parser.add_argument("--output", required=True, type=Path)
    args = parser.parse_args()

    image = Image.open(args.input).convert("RGBA")
    alpha = image.getchannel("A")
    if alpha.getextrema()[0] != 0:
        raise ValueError("Input icon must contain transparent pixels.")

    bounds = alpha.getbbox()
    if bounds is None:
        raise ValueError("Input icon is fully transparent.")

    subject = image.crop(bounds)
    side = max(subject.size)
    padding = max(12, round(side * 0.08))
    canvas = Image.new("RGBA", (side + padding * 2, side + padding * 2), (0, 0, 0, 0))
    canvas.alpha_composite(subject, ((canvas.width - subject.width) // 2, (canvas.height - subject.height) // 2))

    args.output.parent.mkdir(parents=True, exist_ok=True)
    canvas.save(
        args.output,
        format="ICO",
        sizes=[(16, 16), (20, 20), (24, 24), (32, 32), (40, 40), (48, 48), (64, 64), (128, 128), (256, 256)],
    )
    print(f"Wrote {args.output}")


if __name__ == "__main__":
    main()
