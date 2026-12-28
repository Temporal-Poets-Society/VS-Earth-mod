"""Reads the game's loose JSON: comments, keys without quotes, single quotes and commas before a closing bracket."""
import json, re

TOKEN = re.compile(r'''
    (?P<text>"(?:\\.|[^"\\])*"|'(?:\\.|[^'\\])*')
  | (?P<comment>//[^\n]*|/\*.*?\*/)
  | (?P<key>[A-Za-z_$][\w$-]*)(?=\s*:)
  | (?P<comma>,)(?=(?:\s|//[^\n]*|/\*.*?\*/)*[}\]])
''', re.X | re.S)


def strict(match):
    if match["text"]:
        return match["text"] if match["text"][0] == '"' else json.dumps(match["text"][1:-1])
    return f'"{match["key"]}"' if match["key"] else " "


def loads(text):
    return json.loads(TOKEN.sub(strict, text.lstrip("﻿")), strict=False)


def field(item, name, default=None):
    """A property by name, whatever its capitals, as the game reads it."""
    return next((v for k, v in item.items() if k.lower() == name.lower()), default)
