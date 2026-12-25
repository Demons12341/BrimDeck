"""Writes src/BrimDeck.Core/Agenda/Holidays.txt: the public holidays and observances of every country and region.

    pip install holidays==0.111 Babel tzdata
    python scripts/holiday-data/generate.py

Holidays: python-holidays (MIT). China's days off and make-up workdays: holiday-cn (MIT), read from GitHub, from the State
Council's notices. Names of regions and the country of each Windows time zone: CLDR, by way of Babel. Run it again each year once
the next year's notice is out (usually in November), with LAST_NOTICE raised.
"""
import json, re, urllib.request, warnings
from collections import defaultdict
from datetime import date
from pathlib import Path

import holidays
from babel import Locale
from babel.core import get_global

warnings.filterwarnings("ignore")
FIRST, LAST = 2025, 2035
LAST_NOTICE = 2027
HERE = Path(__file__).parent
OUT = HERE.parent.parent / "src" / "BrimDeck.Core" / "Agenda" / "Holidays.txt"
# The categories read, the days off first. Those of one faith, school or armed force only are left out.
CATEGORIES = ("public", "government", "optional", "workday", "unofficial", "half_day")
SKIP = {("US", "government")}  # the public ones again, under other names
ZH = dict(line.split("|", 1) for line in (HERE / "names.zh-CN.txt").read_text("utf-8").splitlines() if "|" in line and line[0] != "#")
REGION_ZH = {"HK": "中国香港", "MO": "中国澳门", "TW": "中国台湾"}
REGION_EN = {"HK": "Hong Kong", "MO": "Macao"}


def plain(name):
    """A name without what it says of the date, and that as flags: o a day in lieu, e an estimated date."""
    flags = set()
    while m := re.search(r"\s*\((estimated|observed|in lieu|substitute day|observed, estimated|substituted from [^)]*)\)$", name):
        flags.add("e" if m[1] == "estimated" else "o")
        if "estimated" in m[1]: flags.add("e")
        name = name[:m.start()]
    if name == "Day off": flags.discard("o")
    if m := re.match(r"(?:Alternative holiday for|Compensatory rest day for|Day off for) (.+)$", name):
        flags.add("o"); name = m[1]
    return name, flags


PATTERNS = [
    (r"(.+) \((?:from \d+[ap]m|Afternoon)\)", "{}"),
    (r"(.+) Joint Holiday", "{}共同假期"),
    (r"(.+) (?:\(Second Day\)|Second Day)", "{}次日"),
    (r"(.+) \(additional holiday\)", "{}额外假日"),
    (r"(?:The day following|Day Following|Day following|Day after the|Day after|Day After) (?:the )?(.+)", "{}次日"),
    (r"(?:The day preceding|Day Before) (.+)", "{}前一天"),
    (r".+ Full Moon Poya Day", "月圆日"),
]


def chinese(name):
    if name in ZH: return ZH[name]
    if name.startswith("The ") and name[4:] in ZH: return ZH[name[4:]]
    for pattern, words in PATTERNS:
        if m := re.fullmatch(pattern, name):
            if not m.groups(): return words
            if inner := chinese(m[1]): return words.format(inner)
    return ""


def split(text):
    return [part.strip() for part in text.split("; ")]


start = date(FIRST, 1, 1)
names, index, regions = [], {}, []
en, zh = Locale("en").territories, Locale("zh", "Hans").territories
localized = holidays.list_localized_countries()
for code in sorted(holidays.list_supported_countries(include_aliases=False)):
    found = defaultdict(dict)  # (name, observed) -> day -> flags
    order = []
    if code != "CN":  # China's festivals are worked out in the app, its days off are below
        cls = type(holidays.country_holidays(code))
        options = {"language": "en_US"} if "en_US" in localized.get(code, []) else {}
        for category in CATEGORIES:
            if category not in cls.supported_categories or (code, category) in SKIP: continue
            days = holidays.country_holidays(code, years=range(FIRST, LAST + 1), categories=(category,), **options)
            for day, text in sorted(days.items()):
                for each in split(text):
                    name, flags = plain(each)
                    key = (name, "o" in flags)
                    if key not in found: order.append(key)
                    found[key].setdefault((day - start).days, ("h" if category == "public" else "") + ("e" if "e" in flags else ""))
    if not found and code != "CN": continue
    parts = []
    for name, observed in order:
        if name not in index:
            index[name] = len(names); names.append(name)
        by = defaultdict(list)
        for day, flags in sorted(found[name, observed].items()): by[flags].append(day)
        for flags, days in by.items():
            parts.append(f"{index[name]}{flags}{'o' if observed else ''}:{','.join(map(str, days))}")
    regions.append(f"{code}|{REGION_EN.get(code) or en.get(code, code)}|{REGION_ZH.get(code) or zh.get(code, code)}|{' '.join(parts)}")

breaks = []
for year in range(FIRST, LAST_NOTICE + 1):
    url = f"https://raw.githubusercontent.com/NateScarlet/holiday-cn/master/{year}.json"
    days = json.load(urllib.request.urlopen(url, timeout=30))["days"]
    assert days, f"no notice for {year}"
    by = defaultdict(lambda: ([], []))
    for day in days: by[day["name"]][0 if day["isOffDay"] else 1].append(day["date"])
    for name, (off, work) in by.items():
        assert len(off) == (date.fromisoformat(off[-1]) - date.fromisoformat(off[0])).days + 1, name
        breaks.append(f"{name}|{off[0]}|{len(off)}|{','.join(work)}")

territories = get_global("zone_territories")
zones = [f"{windows}|{territories[iana]}" for windows, iana in sorted(get_global("windows_zone_mapping").items()) if territories.get(iana, "001") not in ("001", "ZZ")]

lines = ["# Generated by scripts/holiday-data/generate.py; do not edit. Holidays: python-holidays " + holidays.__version__ + " (MIT). China's days off: holiday-cn (MIT).",
         f"# name[h day off][e estimated][o in lieu]:days since {start}", "@names"]
missing = [name for name in names if not chinese(name)]
lines += [f"{name}|{chinese(name)}" for name in names]
lines += ["@regions", *regions, "@breaks CN", *breaks, "@zones", *zones, ""]
OUT.write_text("\n".join(lines), "utf-8", newline="\n")
print(len(names), "names,", len(missing), "without Chinese,", len(regions), "regions,", OUT.stat().st_size, "bytes")
print("\n".join(missing))
