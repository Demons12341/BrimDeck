"""Writes src/BrimDeck.Core/Agenda/Holidays.txt: the public holidays and observances of every country and region.

    pip install holidays==0.111 Babel tzdata
    python scripts/holiday-data/generate.py

Holidays: python-holidays (MIT). China's days off and make-up workdays: holiday-cn (MIT), read from GitHub, from the State
Council's notices. Names of regions and the country of each Windows time zone: CLDR, by way of Babel. Run it again each year once
the next year's notice is out (usually in November), with LAST_NOTICE raised.
"""
import json, re, urllib.request, warnings
from collections import defaultdict
from datetime import date, timedelta
from pathlib import Path

import holidays
from babel import Locale
from babel.core import get_global

warnings.filterwarnings("ignore")
# Some years back, and as far ahead as a month is likely to be looked up; dates that depend on the moon are estimates further on.
FIRST, LAST = 2020, 2050
LAST_NOTICE = 2027
HERE = Path(__file__).parent
OUT = HERE.parent.parent / "src" / "BrimDeck.Core" / "Agenda" / "Holidays.txt"
# The categories read, the public holidays first, which are named first on a day. Those of one faith, school or armed force only are left out.
CATEGORIES = ("public", "government", "optional", "workday", "unofficial", "half_day")
SKIP = {("US", "government")}  # the public ones again, under other names
# "Spring Festival" is Chinese New Year elsewhere; these are other festivals.
RENAMED = {("AZ", "Spring Festival"): "Novruz", ("TM", "Spring Festival"): "National Spring Holiday", ("EG", "Spring Festival"): "Sham El Nessim"}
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


def chinese(name, code=""):
    """A name in Chinese; "NF:Foundation Day" in the list is what the name means in that country alone."""
    if f"{code}:{name}" in ZH: return ZH[f"{code}:{name}"]
    if name in ZH: return ZH[name]
    if name.startswith("The ") and name[4:] in ZH: return ZH[name[4:]]
    for pattern, words in PATTERNS:
        if m := re.fullmatch(pattern, name):
            if not m.groups(): return words
            if inner := chinese(m[1]): return words.format(inner)
    return ""


def kept_in_parts(code, options, whole):
    """The public holidays at least half of a country's states or provinces keep that its own list lacks: two lists of day -> names,
    those every one of them keeps and those only some do."""
    # A city or a district of a state ("Brisbane", "NSW Western", "Zone A") is written out; the states are codes.
    parts = [part for part in type(holidays.country_holidays(code)).subdivisions if not re.search("[a-z]", part)]
    count = defaultdict(int)
    for part in parts if len(parts) > 1 else ():
        for day, text in holidays.country_holidays(code, subdiv=part, years=range(FIRST, LAST + 1), **options).items():
            for each in split(text):
                if each not in split(whole.get(day, "")): count[day, each] += 1
    every, some = defaultdict(list), defaultdict(list)
    for (day, name), n in sorted(count.items()):
        if n * 2 >= len(parts): (every if n == len(parts) else some)[day].append(name)
    return [{day: "; ".join(each) for day, each in found.items()} for found in (every, some)]


def taiwans_eves(found):
    """Taiwan's days off from 2026 on begin the day before the eve, which the library names as the eve too, and so their days in lieu."""
    eve, before = "Chinese New Year's Eve", "Day before Chinese New Year's Eve"
    days, lieu = found[eve, False], found.get((eve, True), {})
    earlier = [day for day in days if day + 1 in days]
    # The days in lieu are for those that fell on a weekend, in their order.
    moved = []
    for first in earlier:
        off = [day for day in sorted(lieu) if first < day < first + 15]
        if off and (start + timedelta(first)).weekday() > 4: moved.append(off[0])
    for observed, some in ((False, earlier), (True, moved)):
        for day in some: found[before, observed][day] = found[eve, observed].pop(day)
    return [(before, False), (before, True)]


def said_twice(found):
    """Takes out what a day's other name says already: "X (from 12pm)" beside X, "The day following X" beside a day in lieu of X."""
    for (name, observed), days in found.items():
        if m := re.fullmatch(r"(.+) \((?:from \d+[ap]m|Afternoon)\)", name): other = (m[1], observed)
        elif m := re.fullmatch(r"(?:The day following|Day following) (?:the )?(.+)", name): other = (m[1], True)
        else: continue
        for day in [day for day in days if day in found.get(other, {})]: del days[day]


def without_seasons(days):
    """Without the runs of over two weeks: a season (Mongolia's 46 "New Harvest Days"), not a day."""
    kept, run = {}, []
    for day in [*sorted(days), None]:
        if run and day != run[-1] + 1:
            if len(run) <= 15: kept.update((each, days[each]) for each in run)
            run = []
        run.append(day)
    return kept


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
        lists = {category: holidays.country_holidays(code, years=range(FIRST, LAST + 1), categories=(category,), **options)
                 for category in CATEGORIES if category in cls.supported_categories and (code, category) not in SKIP}
        # Those of the parts of the country go last, and only where no other list has the name on the day.
        lists["every part"], lists["parts"] = kept_in_parts(code, options, lists.get("public", {}))
        for category, days in lists.items():
            for day, text in sorted(days.items()):
                for each in split(text):
                    name, flags = plain(each)
                    name = RENAMED.get((code, name), name)
                    key = (name, "o" in flags)
                    if key not in found: order.append(key)
                    found[key].setdefault((day - start).days, ("e" if "e" in flags else "") + ("p" if category == "parts" else ""))
    if not found and code != "CN": continue
    if code == "TW": order += taiwans_eves(found)
    said_twice(found)
    parts = []
    for name, observed in order:
        days = without_seasons(found[name, observed])
        if not days: continue
        key = (name, chinese(name, code))
        if key not in index:
            index[key] = len(names); names.append(key)
        by = defaultdict(list)
        for day, flags in days.items(): by[flags].append(day)
        for flags, some in by.items():
            parts.append(f"{index[key]}{flags}{'o' if observed else ''}:{','.join(map(str, some))}")
    regions.append(f"{code}|{REGION_EN.get(code) or en.get(code, code)}|{REGION_ZH.get(code) or zh.get(code, code)}|{' '.join(parts)}")

breaks = []
for year in range(FIRST, LAST_NOTICE + 1):
    url = f"https://raw.githubusercontent.com/NateScarlet/holiday-cn/master/{year}.json"
    days = json.load(urllib.request.urlopen(url, timeout=30))["days"]
    assert days, f"no notice for {year}"
    by = defaultdict(lambda: ([], []))
    for day in days: by[day["name"]][0 if day["isOffDay"] else 1].append(day["date"])
    for name, (off, work) in by.items():
        first, last = (date.fromisoformat(end(off)) for end in (min, max))
        # A weekend day within the break that the notice does not name (2014, 2015) is one of its days.
        whole = [first + timedelta(i) for i in range((last - first).days + 1)]
        assert all(day.isoformat() in off or day.weekday() > 4 for day in whole), (name, off)
        # A day worked instead is a weekend's; the notice of 2020 also names the Monday work began again on.
        work = sorted(day for day in set(work) if date.fromisoformat(day).weekday() > 4)
        breaks.append(f"{name}|{first}|{len(whole)}|{','.join(work)}")

# Windows' zones go by their old city names (Asia/Calcutta), the countries by the new ones.
territories, aliases = get_global("zone_territories"), get_global("zone_aliases")
zones = []
for windows, iana in sorted(get_global("windows_zone_mapping").items()):
    country = territories.get(iana) or territories.get(aliases.get(iana), "ZZ")
    if country not in ("001", "ZZ"): zones.append(f"{windows}|{country}")
    else: assert iana.startswith("Etc/"), f"no country for {windows} ({iana})"

lines = ["# Generated by scripts/holiday-data/generate.py; do not edit. Holidays: python-holidays " + holidays.__version__ + " (MIT). China's days off: holiday-cn (MIT).",
         f"# name[e estimated][p in parts of the country][o in lieu]:days since {start}", "@names"]
missing = [name for name, words in names if not words]
lines += [f"{name}|{words}" for name, words in names]
lines += ["@regions", *regions, "@breaks CN", *breaks, "@zones", *zones, ""]
OUT.write_text("\n".join(lines), "utf-8", newline="\n")
print(len(names), "names,", len(missing), "without Chinese,", len(regions), "regions,", OUT.stat().st_size, "bytes")
print("\n".join(missing))
