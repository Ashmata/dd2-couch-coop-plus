#!/usr/bin/env python3
"""Mock host for the controller page: serves the page and speaks docs/protocol.md, with a scripted fight.

Standard library only; works with Linux/WSL python3 and Windows python.exe.

    python3 mock_server.py                      # http://127.0.0.1:26970/?t=<code> is printed
    python3 mock_server.py --bind 0.0.0.0       # reachable from a phone on the same network
    python3 mock_server.py --approve-now --speed 2 --mode failed

Every connected page is seat 2 ("the page under test"); seat 1 is a pretend host who plays by itself.
Fault injection: flags below, or at runtime through  GET /ctl?key=value&...  (see ctl() for keys) and
GET /ctl/log (JSON of everything the page sent).
"""
import os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import argparse, base64, hashlib, json, os, random, re, socketserver, struct, sys, threading, time, urllib.parse, zlib

import sealed, typed_code
from mock_share import ShareMock

HERE = os.path.dirname(os.path.abspath(__file__))
PAGE = os.path.normpath(os.path.join(HERE, "..", "..", "src", "Plugin", "Web", "page", "index.html"))
WS_GUID = "258EAFA5-E914-47DA-95CA-C5AB0DC85B11"
# The real server sends exactly this with the page; the mock sends it too so the page is tested under it.
ROOM = "mockroomabcdefgh"                                       # the room page /g/<ROOM>/ (16 of a-z2-7, like the relay's)
CSP = ("default-src 'self'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; img-src 'self' data:; "
       "connect-src 'self' ws: wss:; base-uri 'none'; form-action 'none'; frame-ancestors 'none'")
SHARE_CSP = ("default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; img-src data:; connect-src 'self' ws:; "
             "base-uri 'none'; form-action 'none'; frame-ancestors 'none'")   # as MiniServer.SharePageCsp
BAD_ID = "AAAAAAAAAAA"
HELLO_KEYS = ("type", "token", "name", "peer", "role", "claim", "device", "signalSeen")   # all a page's hello may carry
MODES = ("ok", "stale", "notYours", "nothingToDecide", "invalidOption", "busy", "badRequest", "failed", "silent", "silent-once")
MESSAGES = {
    "ok": "Done.", "stale": "Too late: that choice is no longer open.", "notYours": "That hero is not yours to command.",
    "nothingToDecide": "Nothing to decide right now.", "invalidOption": "That target is not allowed for this skill.",
    "busy": "The game is busy. Try again in a moment.", "badRequest": "The host did not understand that.",
    "failed": "The game refused that order: the skill could not be used.",
}

# Icons (optional protocol fields). ICON_FOR says which address a skill / hero / enemy advertises; only the addresses in
# ICON_FILES really exist, so the others answer 404. Things missing from ICON_FOR never get an icon at all.
ICON_FOR = {
    "hwm_wicked_slice": "/icon/skill/hwm_wicked_slice.png",
    "hwm_pistol_shot": "/icon/skill/hwm_pistol_shot.png",      # only advertised "later" (round 2, or /ctl?lateicons=1)
    "hwm_take_aim": "/icon/skill/hwm_take_aim.png",            # advertised, but 404
    "pd_noxious_blast": "/icon/skill/pd_noxious_blast.png",
    271: "/icon/hero/highwayman.png", 269: "/icon/hero/man_at_arms.png",
    276: "/icon/hero/vestal.png",                              # advertised, but 404
    279: "/icon/enemy/lost_soul.png", 281: "/icon/enemy/bone_archer.png",
    280: "http://example.invalid/not-allowed.png",             # the page must refuse anything that is not /icon/...
}
LATE_ICONS = ("hwm_pistol_shot",)
ICON_FILES = {   # address -> (width, height, colour, shape)
    "/icon/skill/hwm_wicked_slice.png": (64, 64, (226, 96, 79), "diamond"),
    "/icon/skill/hwm_pistol_shot.png": (64, 64, (240, 138, 46), "disc"),
    "/icon/skill/pd_noxious_blast.png": (64, 64, (127, 207, 138), "diamond"),
    "/icon/hero/highwayman.png": (48, 64, (111, 192, 187), "disc"),
    "/icon/hero/man_at_arms.png": (64, 48, (179, 165, 145), "disc"),
    "/icon/enemy/lost_soul.png": (64, 64, (150, 120, 200), "disc"),
    "/icon/enemy/bone_archer.png": (40, 64, (226, 96, 79), "diamond"),
}
ICON_FILES.update({
    "/icon/item/relics.png": (64, 64, (240, 193, 75), "disc"),
    "/icon/item/trinket_sharpening_stone.png": (64, 64, (150, 160, 170), "diamond"),
    "/icon/item/trinket_lucky_coin.png": (64, 64, (240, 193, 75), "diamond"),
    "/icon/item/combat_laudanum.png": (40, 64, (127, 207, 138), "disc"),
    "/icon/skill/hwm_grapeshot.png": (64, 64, (179, 165, 145), "disc"),
})
ITEM_ICONS = {"relics", "trinket_sharpening_stone", "trinket_lucky_coin", "combat_laudanum",
              "inn_whiskey"}                                    # inn_whiskey is advertised but answers 404
ICON_FOR["hwm_grapeshot"] = "/icon/skill/hwm_grapeshot.png"
ICON_FILES.update({
    "/icon/ui/road_rough.png": (64, 64, (179, 165, 145), "diamond"),
    "/icon/ui/road_cultist.png": (64, 64, (226, 96, 79), "disc"),
    "/icon/ui/region_sprawl.png": (64, 48, (240, 138, 46), "disc"),
    # map stops (MapFeed): two-word types had no picture in the game (play-test log 2026-12-10)
    "/icon/ui/node_gate.png": (64, 64, (179, 165, 145), "disc"),
    "/icon/ui/node_storyassist.png": (64, 64, (240, 193, 75), "diamond"),
    "/icon/ui/node_watchtower.png": (64, 64, (111, 192, 187), "disc"),
    "/icon/ui/token_dodge.png": (64, 64, (111, 192, 187), "disc"),       # token_blind is asked for too, but answers 404
    "/icon/ui/token_block.png": (64, 64, (179, 165, 145), "diamond"),
})
ICON_PATH = re.compile(r"^/icon/(skill|hero|enemy|item|ui)/[a-z0-9_]{1,64}\.png$")

# ---- group decisions (docs/group-decisions.md): what the mock can open ----
def _opt(i, label, desc, icon=None, tags=(), by=None):
    o = {"id": str(i), "label": label, "desc": desc, "tags": [{"text": t, "tone": tone} for t, tone in tags], "proposedBy": by}
    if icon:
        o["icon"] = "/icon/ui/%s.png" % icon
    return o


DECISIONS = {
    "fork": dict(shape="vote", moment="fork", title="Which road?", subtitle="The coach waits at the fork.", options=[
        _opt(0, "Left road", "Rough going: the wheels will suffer.", "road_rough", [("Hospital ahead", "good"), ("Wheel damage", "bad")]),
        _opt(1, "Middle road", "A quiet stretch. Nothing is known about it.", None, [("Unscouted", "neutral")]),
        _opt(2, "Right road", "Cultists were seen on this road.", "road_cultist", [("Fight likely", "bad"), ("Oasis ahead", "good")])]),
    "fork2": dict(shape="vote", moment="fork", title="Which road?", subtitle="The coach waits at the fork.", options=[
        _opt(0, "Left road", "Rough going: the wheels will suffer.", "road_rough", [("Hospital ahead", "good")]),
        _opt(1, "Right road", "Cultists were seen on this road.", "road_cultist", [("Fight likely", "bad")])]),
    "node": dict(shape="vote", moment="node", title="What do we do here?", subtitle="A wrecked cart blocks the road.", options=[
        _opt(0, "Search the wreck", "Gain supplies. Odile takes 2 stress.", None, [("Loot", "good"), ("Stress", "bad")], 271),
        _opt(1, "Help the survivors", "Lose 1 food. The flame burns brighter.", None, [("Hope", "good")], 269),
        _opt(2, "Move on", "Nothing gained, nothing lost.", None, [], 274)]),
    "region": dict(shape="vote", moment="region", title="Where to next?", subtitle="Choose the next region before setting out.", options=[
        _opt(0, "The Sprawl", "A burning city. Fire and fanatics.", "region_sprawl", [("Modifier: scorched roads", "neutral"), ("Goal: reach the Inn with 3 torches", "good")]),
        _opt(1, "The Foetor", "Rot and gluttony. Disease is everywhere.", None, [("Modifier: spoiled food", "bad"), ("Goal: win 2 road battles", "good")]),
        _opt(2, "The Tangle", "An overgrown graveyard of soldiers.", None, [("Modifier: thick fog", "neutral"), ("Goal: visit a Shrine", "good")])]),
    "confession": dict(shape="vote", moment="confession", title="Which confession?", subtitle="This decides the whole expedition.", options=[
        _opt(0, "Denial", "The first confession. A shorter road.", None, [("Short", "good")]),
        _opt(1, "Resentment", "A longer road and a harder end.", None, [("Long", "neutral"), ("Harder", "bad")])]),
    "shrine": dict(shape="vote", moment="shrine", title="Who enters the shrine?", subtitle="One hero faces their past.", options=[
        _opt(0, "Vann", "Highwayman. Chapter 2 of 5.", None, [], 271), _opt(1, "Garrick", "Man-at-Arms. Chapter 1 of 5.", None, [], 269)]),
    "empty": dict(shape="vote", moment="mystery", title="Something is happening", subtitle="", options=[]),
    "rest": dict(shape="ready", moment="inn", title="Rest for the night?", subtitle="Ends the evening at the Inn.", button="Rest"),
    "embark": dict(shape="ready", moment="embark", title="Set out?", subtitle="There is no turning back once the coach leaves.", button="Set out", hold=True),
    "retreat": dict(shape="ready", moment="retreat", title="Retreat from this fight?", subtitle="The party flees. Everyone takes stress.", button="Retreat", canDecline=True),
    "done": dict(shape="ready", moment="hospital", title="Leave the hospital?", subtitle="Nobody is dragged away mid-treatment.", button="Done here"),
}
PLACES = {
    "inn": {"kind": "inn", "title": "At the Inn", "lines": ["The party is resting, eating and shopping.", "Host is browsing the provisioner."], "canPropose": ["rest"]},
    "hospital": {"kind": "hospital", "title": "At the hospital", "lines": ["Treatments cost relics from the shared purse."], "canPropose": ["done"]},
    "hoarder": {"kind": "hoarder", "title": "At the hoarder", "lines": ["Trinkets and supplies for sale."], "canPropose": ["done"]},
    "road": {"kind": "road", "title": "On the road", "lines": ["The coach is rolling toward the next stop."], "canPropose": []},
    "node": {"kind": "node", "nodeType": "combat", "title": "At a stop", "lines": [], "canPropose": []},   # still parked where a road fight was
}
ALL_HEROES = [271, 274, 269, 276]


def thing(i, name, desc, kind, usable=None, qty=1):
    return {"id": i, "name": name, "desc": desc, "kind": kind, "qty": qty, "usableBy": usable}


def skill(i, name, equipped, desc, **more):
    return dict({"id": i, "name": name, "equipped": equipped, "mastered": False, "locked": False, "desc": desc}, **more)


def make_png(w, h, rgb, shape):
    """Tiny PNG writer: transparent background, one solid shape with a lighter centre."""
    light = tuple(min(255, c + 60) for c in rgb)
    raw = bytearray()
    for y in range(h):
        raw.append(0)
        for x in range(w):
            dx, dy = (x + 0.5 - w / 2) / (w / 2), (y + 0.5 - h / 2) / (h / 2)
            d = abs(dx) + abs(dy) if shape == "diamond" else (dx * dx + dy * dy) ** 0.5
            raw += bytes(light + (255,)) if d < 0.4 else bytes(rgb + (255,)) if d < 0.95 else b"\0\0\0\0"

    def chunk(kind, data):
        return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data) & 0xFFFFFFFF)
    return (b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, 6, 0, 0, 0))
            + chunk(b"IDAT", zlib.compress(bytes(raw), 9)) + chunk(b"IEND", b""))


class Game:
    def __init__(self, a):
        self.lock = threading.RLock()
        self.rng = random.Random(7)
        self.conns = []
        self.devices = {}           # device token -> name (approved devices)
        self.results = {}           # act id -> result (so a repeated id is recognised)
        self.seen_ids = set()
        self.log = {"hellos": [], "acts": [], "renames": [], "other": [], "icons": [], "extras": []}
        self.sh = ShareMock()        # the screen share (mock_share.py)
        # table extras (docs/protocol-addons.md): signals, dibs, wishlists
        self.sig_times, self.dibs, self.wishes = [], {}, {}
        # selling from the shared bag (Hub/Selling.cs): None = nobody buys; else "inn" | "shop" | "stuck" | "hostonly"
        self.selling = None
        self.late_icons = False
        self.log["manages"] = []
        self.log["sealed_errors"], self.log["refused"], self.log["his"] = [], [], []
        # group decisions
        self.log["decisions"] = []
        self.decision, self.dseq = None, 16
        self.place = PLACES.get(a.place)
        self.bag_over = None
        self.drops, self.drop_votes, self.drop_stamp, self.drop_why = [], [], 1, ""
        self.me_taken = False                               # 'Play for Them' is on for the page's own seat
        self.reject_msg = ""                                # the sentence that comes with 'rejected' (rejectmsg=...)
        self.you_host = False                               # the page's seat is told it is the host (you.isHost), nothing else changes
        self.tied_only = []                                 # after a dice tie, name these seats as the tied ones
        self.held_now = lambda: []
        self.host_played = False                                 # seat 1 is played for: a vote does not wait for it
        self.host_away = self.host_quiet = self.seat3 = False   # host_quiet: the phone stopped answering but its line is open (still waited for)
        self.s3 = {"state": "connected", "takeover": False}     # seat 3 (Dana) as the host's phone changes it
        self.log["hostseats"] = []
        self.log["heromoves"] = []
        self.asks = []                                      # open questions for a hero (Core/Session.Heroes.cs)
        self.dmode, self.ddelay_ms = "ok", 0
        self.dice_script, self.roll_ms, self.linger_ms = None, 700, 6000
        self.seat4 = False                                  # seat4=1: a fourth player, Bram (four dice)
        self.dice_art = True                                # diceart=0: the dice pictures do not arrive (the page draws the die plainly)
        self.dice_ago = 0                                   # diceago=<ms>: every thrown die claims to be this much older (a phone that wakes late)
        self.dpartner, self.dpartner_ms = a.partner, 1500        # none | agree | disagree | decline: what the pretend host does by itself
        # version 3: sealed channel
        self.wire = a.wire                                   # "v3" (sealed, ?kid=) or "legacy" (plain, ?t=)
        self.key = sealed.key_from_text(a.key) if a.key else sealed.new_key()
        self.legacy_token = a.token or base64.b16encode(os.urandom(16)).decode().lower()
        # typed code (docs/typed-code.md): the page is also served at /g/<ROOM>/, like the relay does
        self.code, self.code_wrong = None, 0
        self.hello_deadline = a.hello_deadline
        self.bad_echo = self.bad_sid = self.bulk = False
        self.refuse = ""                                     # "" | "403" | "1008": turn every new connection away
        self.mmode, self.mdelay_ms = a.manage_mode, a.manage_delay_ms
        self.manage_force, self.legacy = a.manage, a.legacy          # manage: auto (closed in a fight) | open | closed
        self.mv, self.mopen = 0, None
        self.items_open, self.locked_items = True, set()       # locked: the game will not let that item be taken off
        self.reset_party()
        self.mode, self.delay_ms, self.speed = a.mode, a.delay_ms, max(0.1, a.speed)
        self.approve_ms = 0 if a.approve_now else a.approve_ms
        self.host_claim = ""   # the HOST CONTROLLER QR's one-time code (/ctl?hostclaim=...); used up by the first hello that brings it
        self.reject, self.takeover, self.hold = a.reject, a.takeover, a.hold
        self.v = 400
        self.deadline, self.next_fn = None, None
        self.reset(a.start == "lobby")

    # ----- version 2: hero sheets and the shared bag (kept across fights) -----
    def reset_party(self):
        coin = thing("trinket_lucky_coin", "Lucky Coin", "+5% crit chance.", "trinket", ALL_HEROES)
        self.sheets = {
            271: {"path": "Sharpshot", "skillSlots": 5,
                  "stats": [{"key": "speed", "label": "Speed", "value": "5"}, {"key": "resist.bleed", "label": "Bleed resist", "value": "30%"},
                            {"key": "resist.stun", "label": "Stun resist", "value": "20%"}],
                  "facts": {"fit": [40, 60, 80, 20], "reach": [60, 80, 60, 20], "aid": "", "roles": ["Flexible Rank", "Ranged Dmg", "Riposte"], "goal": "Win 3 road battles"},
                  "quirks": [{"name": "Hard Noggin", "good": True, "desc": "+15% stun resistance."},
                             {"name": "Nervous", "good": False, "desc": "+10% stress taken."}],
                  "skills": [skill("hwm_wicked_slice", "Wicked Slice", True, "Melee. Ranks 1-3 hit enemy ranks 1-2. 4-8 damage.", mastered=True),
                             skill("hwm_pistol_shot", "Pistol Shot", True, "Ranged. Hits enemy ranks 2-4. 3-6 damage."),
                             skill("hwm_take_aim", "Take Aim", True, "Self. Gain crit and dodge tokens."),
                             skill("hwm_duelists_advance", "Duelist's Advance", True, "Move forward 1. Gain riposte."),
                             skill("hwm_grapeshot", "Grapeshot Blast", False, "Ranged. Hits enemy ranks 1-3 for reduced damage."),
                             skill("hwm_tracking_shot", "Tracking Shot", False, "Ranged. Removes dodge and stealth from the target."),
                             skill("hwm_double_tap", "Double Tap", False, "Not learned yet. Visit a Shrine of Reflection.", locked=True)],
                  "trinkets": [coin, None], "combatItem": None},
            274: {"path": "Alchemist", "skillSlots": 5,
                  "stats": [{"label": "Speed", "value": "7"}, {"label": "Max HP", "value": "28"}],
                  "quirks": [{"name": "Steady", "good": True, "desc": "-10% stress taken."}],
                  "skills": [skill("pd_noxious_blast", "Noxious Blast", True, "Ranged. Applies blight."),
                             skill("pd_blinding_gas", "Blinding Gas", True, "Ranged. Blinds enemy ranks 3-4."),
                             skill("pd_battlefield_medicine", "Battlefield Medicine", True, "Heal an ally and cure bleed and blight."),
                             skill("pd_incision", "Incision", True, "Melee. Applies bleed."),
                             skill("pd_ounce_of_prevention", "Ounce of Prevention", True, "Party gains resistances."),
                             skill("pd_plague_grenade", "Plague Grenade", False, "Ranged. Blights enemy ranks 3-4.")],
                  "trinkets": [thing("trinket_bloodied_bandage", "Bloodied Bandage", "+10% healing done.", "trinket", ALL_HEROES),
                               thing("trinket_old_compass", "Old Compass", "+1 speed.", "trinket", ALL_HEROES)],
                  "combatItem": thing("combat_healing_salve", "Healing Salve", "Heal 25% of max HP.", "combat", ALL_HEROES)},
            269: {"path": "Bulwark", "skillSlots": 5, "stats": [{"label": "Speed", "value": "2"}],
                  "quirks": [{"name": "Tough", "good": True, "desc": "+10% max HP."}],
                  "skills": [skill("maa_crush", "Crush", True, "Melee. Heavy hit."), skill("maa_defender", "Defender", True, "Guard an ally."),
                             skill("maa_bolster", "Bolster", False, "Party gains block.")],
                  "trinkets": [thing("trinket_iron_ring", "Iron Ring", "+1 block token at start of fight.", "trinket", ALL_HEROES), None], "combatItem": None},
            276: {"path": "Confessor", "skillSlots": 5, "stats": [{"label": "Speed", "value": "4"}], "quirks": [],
                  "skills": [skill("ves_judgement", "Judgement", True, "Ranged. Holy damage."), skill("ves_divine_grace", "Divine Grace", True, "Heal an ally.")],
                  "trinkets": [None, None], "combatItem": None},
        }
        self.bag = [
            thing("trinket_sharpening_stone", "Sharpening Stone", "+10% damage with melee skills.", "trinket", ALL_HEROES),
            thing("trinket_rosary", "Vestal's Rosary", "Vestal only. +15% healing done.", "trinket", [276]),
            thing("combat_laudanum", "Laudanum", "Removes horror. Reduces stress by 1.", "combat", ALL_HEROES, 2),
            thing("inn_whiskey", "Whiskey", "Inn item. Reduces stress, may cause a hangover.", "inn"),
            thing("stagecoach_wheel_spikes", "Wheel Spikes", "Stagecoach upgrade. Less wheel damage.", "stagecoach"),
        ]
        self.bag_slots = 12
        self.currencies = [{"id": "relics", "name": "Relics", "amount": 34}, {"id": "baubles", "name": "Baubles", "amount": 120}]

    def manage_state(self):
        is_open = {"open": True, "closed": False}.get(self.manage_force, not self.in_combat)
        if is_open != self.mopen:
            self.mopen, self.mv = is_open, self.bump()
        items = is_open and self.items_open          # as the real server: skills can be open while items are not
        return {"v": self.mv, "open": is_open, "why": None if is_open else "In a fight",
                "itemsOpen": items, "itemsWhy": None if items or not is_open else "An encounter is on screen"}

    @staticmethod
    def item_out(it, key):
        if it is None:
            return None
        out = {"key": key, "id": it["id"], "name": it["name"], "desc": it["desc"], "qty": 1}
        if it["id"] in getattr(Game, "LOCKED", ()):
            out["locked"] = True
        if it["id"] in ITEM_ICONS:
            out["icon"] = "/icon/item/%s.png" % it["id"]
        return out

    BONDS = {(269, 271): ("Respectful", 1, True, 18), (271, 274): ("Friendly", 1, False, 15), (271, 276): ("Unfriendly", -1, False, 6),
             (269, 274): ("Neutral", 0, False, 9), (269, 276): ("Hateful", -1, True, 2), (274, 276): ("Very Friendly", 1, False, 17)}

    def bonds_out(self, hid):
        out = []
        for (a, b), (label, tone, formed, score) in self.BONDS.items():
            if hid in (a, b):
                out.append({"hero": b if hid == a else a, "label": label, "tone": tone, "formed": formed, "score": score, "max": 20,
                            "desc": label + ": Possible to form a positive relationship.\nPositive Relationship (38%)\n33% Base\n5% Quirks"})
        return out

    def sheet_out(self, hid):
        sh = self.sheets[hid]
        return {**sh.get("facts", {}), "path": sh["path"], "stats": sh["stats"], "quirks": sh["quirks"], "skillSlots": sh["skillSlots"], "bonds": self.bonds_out(hid),
                "skills": [dict(k, icon=ICON_FOR[k["id"]]) if k["id"] in ICON_FOR and k["id"] != "hwm_take_aim" else dict(k) for k in sh["skills"]],
                "trinketSlots": len(sh["trinkets"]),
                "trinkets": [self.item_out(t, "t%d:%s" % (n, t["id"])) if t else None for n, t in enumerate(sh["trinkets"])],
                "combatItem": self.item_out(sh["combatItem"], "c0:%s" % sh["combatItem"]["id"]) if sh["combatItem"] else None}

    def bag_out(self):
        items = []
        for n, it in enumerate(self.bag):
            o = dict(self.item_out(it, "%d:%s" % (n, it["id"])), kind=it["kind"], qty=it["qty"])
            if it["usableBy"] is not None:
                o["usableBy"] = it["usableBy"]
            items.append(o)
        return {"slots": self.bag_slots, "used": len(self.bag), "items": items,
                "currencies": [dict(c, icon="/icon/item/%s.png" % c["id"]) if c["id"] in ITEM_ICONS else dict(c) for c in self.currencies]}

    def to_bag(self, it):
        stack = next((b for b in self.bag if b["id"] == it["id"]), None)
        if stack:
            stack["qty"] += 1
        elif len(self.bag) >= self.bag_slots:
            return False
        else:
            self.bag.append(dict(it, qty=1))
        return True

    def from_bag(self, it):
        it["qty"] -= 1
        if it["qty"] <= 0:
            self.bag.remove(it)
        return dict(it, qty=1)

    def on_manage(self, c, m):
        """Returns (result or None, delay in seconds)."""
        self.log["manages"].append(dict(m, at=round(time.time(), 3)))
        mid = str(m.get("id") or "")
        first = mid not in self.seen_ids
        self.seen_ids.add(mid)
        if self.mmode == "silent" or (self.mmode == "silent-once" and first):
            return None, 0
        if mid in self.results:
            return dict(self.results[mid], duplicate=True), 0
        code, text = self.judge_manage(c, m)
        res = {"type": "result", "id": mid, "code": code, "message": text or MESSAGES[code], "duplicate": False}
        self.results[mid] = res
        return res, self.mdelay_ms / 1000.0

    def judge_manage(self, c, m):
        refuse = lambda why: ("failed", "The game refused that order: " + why)
        if self.mmode == "failed":
            return refuse("the bag is full.")
        if self.mmode not in ("ok", "silent", "silent-once"):
            return self.mmode, {"notYours": "That hero belongs to another player."}.get(self.mmode)
        st = self.manage_state()
        if c.status != "seated" or not aid_ok(m):
            return "badRequest", None
        if not st["open"]:
            return "nothingToDecide", "Not now: changes wait until the fight ends."
        if m.get("v") != st["v"]:
            return "stale", None
        hero = next((h for h in self.heroes if h["id"] == m.get("hero")), None)
        if not hero or not (hero["owner"] == 2 or self.takeover):
            return "notYours", "That hero belongs to another player."
        sh, verb, who = self.sheets[hero["id"]], m.get("verb"), c.name
        if verb in ("equipSkill", "unequipSkill"):
            k = next((x for x in sh["skills"] if x["id"] == m.get("skill")), None)
            if not k or k["locked"] or k["equipped"] == (verb == "equipSkill"):
                return "invalidOption", "That skill cannot be changed."
            if verb == "equipSkill" and sum(x["equipped"] for x in sh["skills"]) >= sh["skillSlots"]:
                return refuse("no free skill slot.")
            k["equipped"] = verb == "equipSkill"
            self.note("%s %s %s on %s" % (who, "equipped" if k["equipped"] else "removed", k["name"], hero["name"]))
            return "ok", None
        if verb in ("equipItem", "unequipItem") and not self.items_open:
            return refuse("an encounter is on screen.")
        if verb == "equipItem":
            keys = {"%d:%s" % (n, b["id"]): b for n, b in enumerate(self.bag)}
            it = keys.get(m.get("item"))
            if not it:
                return refuse("that item is no longer in the bag.")
            if it["kind"] not in ("trinket", "combat") or hero["id"] not in (it["usableBy"] or []):
                return "invalidOption", "%s cannot use that." % hero["name"]
            slot = m.get("slot")
            if it["kind"] == "combat":
                old, slot = sh["combatItem"], 0
            else:
                if slot is None:
                    slot = next((n for n, t in enumerate(sh["trinkets"]) if t is None), None)
                if not isinstance(slot, int) or not 0 <= slot < len(sh["trinkets"]):
                    return refuse("no free trinket slot.")
                old = sh["trinkets"][slot]
            new = self.from_bag(it)
            if old and not self.to_bag(old):
                self.to_bag(new)
                return refuse("the bag is full.")
            if it["kind"] == "combat":
                sh["combatItem"] = new
            else:
                sh["trinkets"][slot] = new
            self.note("%s equipped %s on %s" % (who, new["name"], hero["name"]))
            return "ok", None
        if verb == "unequipItem":
            slot, what = m.get("slot"), m.get("what")
            if what == "combat":
                old = sh["combatItem"]
            elif what == "trinket" and isinstance(slot, int) and 0 <= slot < len(sh["trinkets"]):
                old = sh["trinkets"][slot]
            else:
                return "badRequest", None
            if not old:
                return "invalidOption", "That slot is already empty."
            if not self.to_bag(old):
                return refuse("the bag is full.")
            if what == "combat":
                sh["combatItem"] = None
            else:
                sh["trinkets"][slot] = None
            self.note("%s returned %s to the bag" % (who, old["name"]))
            return "ok", None
        return "badRequest", None

    def partner_manage(self):
        """The pretend host equips the rosary on its own hero: a notice arrives and the bag's keys shift."""
        it = next((b for b in self.bag if b["id"] == "trinket_rosary"), None)
        if it:
            self.sheets[276]["trinkets"][0] = self.from_bag(it)
            self.note("Host equipped Vestal's Rosary on Sister Maud")
        self.broadcast()

    # ----- group decisions -----
    def seats_now(self, your_name):
        seats = [{"seat": 1, "name": "Host", "state": "away" if self.host_away or self.host_quiet else "connected", "takeover": self.takeover},
                 {"seat": 2, "name": your_name, "state": "connected", "takeover": self.me_taken}]
        if self.seat3:
            seats.append(dict({"seat": 3, "name": "Dana"}, **self.s3))
        if self.seat4:
            seats.append({"seat": 4, "name": "Bram", "state": "connected", "takeover": False})
        return seats

    def on_host_seat(self, c, m):
        """The host's phone: Play for Them / Give Back and Remove for seat 3 (Coop/Hub/HostPhoneSeats.cs)."""
        self.log["hostseats"].append(m)
        if not self.takeover or not self.seat3 or m.get("seat") != 3:
            return c.send({"type": "hostnote", "ok": False, "text": "That player is not here any more."})
        if m["type"] == "playFor":
            self.s3["takeover"] = m.get("on") is True
            c.send({"type": "hostnote", "ok": True, "text": "You play for Dana now." if self.s3["takeover"] else "Dana has control again."})
        else:
            self.seat3 = False
            c.send({"type": "hostnote", "ok": True, "text": "Dana was removed. Their heroes are yours now."})
        self.broadcast()

    def on_hero(self, c, m):
        """The player screen (Coop/Hub/Heroes.cs), as much of the core's rules as the page can show. The page is seat 2."""
        self.log["heromoves"].append(m)
        host, verb = self.takeover or self.you_host, m.get("verb")
        names = {s["seat"]: s["name"] for s in self.seats_now(c.name)}
        note = lambda ok, text: c.send({"type": "heronote", "ok": ok, "text": text})
        ask = next((a for a in self.asks if a["id"] == m.get("id")), None)
        u = self.unit(ask["hero"] if ask else m.get("hero"))
        if verb == "move" and u:
            if u["owner"] != 2 and not host:
                return note(False, "That hero belongs to %s." % names[u["owner"]])
            if m["seat"] == u["owner"]:
                u.pop("next", None)
            elif self.turn.get("actor") == u["id"] and self.in_combat:
                u["next"] = m["seat"]
                note(True, "%s goes to %s after this action." % (u["name"], names[m["seat"]]))
            else:
                self.give_hero(u, m["seat"])
                note(True, "%s is with %s now." % (u["name"], names[m["seat"]]))
        elif verb == "ask" and u:
            self.asks.append({"id": 900 + len(self.log["heromoves"]), "hero": u["id"], "from": 2})
            note(True, "Asked %s." % names[u["owner"]])
        elif verb == "answer" and ask:
            self.asks.remove(ask)
            if m["yes"]:
                self.give_hero(u, ask["from"])
            note(True, "%s is with %s now." % (u["name"], names[ask["from"]]) if m["yes"] else "%s stays with %s." % (u["name"], names[u["owner"]]))
        elif verb == "withdraw" and ask:
            self.asks.remove(ask)
        self.broadcast()

    def give_hero(self, u, seat):
        u["was"], u["owner"] = u["owner"], seat
        u.pop("next", None)
        self.asks = [a for a in self.asks if a["hero"] != u["id"]]

    def present(self, shape="ready"):
        # Session.VoteSeats: a vote waits for every seat, away or not, until the host plays for it or removes it
        # (hostplayed=1: seat 1 is played for). A ready check (Session.ReadySeats) waits for the seats that are here,
        # and for one whose line only just dropped (hostquiet stands for that here).
        if shape == "vote":
            return [s["seat"] for s in self.seats_now("") if not (s["seat"] == 1 and self.host_played) and not (s["seat"] == 3 and s["takeover"])]
        return [s["seat"] for s in self.seats_now("") if s["state"] == "connected" or s["seat"] == 1 and self.host_quiet and not self.host_away]

    def open_decision(self, kind, ready=()):
        spec = DECISIONS.get(kind)
        if not spec:
            self.decision = None
            return
        self.dseq += 1
        self.decision = dict(spec, id="d%d" % self.dseq, v=self.bump(), kind=kind, picks={}, ready=set(ready), state="open", result=None, declinedBy=None)
        if self.dpartner == "decline" and spec["shape"] == "ready" and spec.get("canDecline"):
            self.later(self.dpartner_ms, lambda d=self.decision: self.host_decline(d))
        elif self.dpartner == "agree" and spec["shape"] == "ready":
            self.later(self.dpartner_ms, lambda d=self.decision: self.set_ready(d, 1, True))

    def later(self, ms, fn):
        def run():
            with self.lock:
                fn()
                self.broadcast()
        threading.Timer(ms / 1000.0, run).start()

    def decision_out(self):
        d = self.decision
        if not d:
            return None
        here = self.present(d["shape"])
        out = {k: d[k] for k in ("id", "v", "shape", "moment", "title", "subtitle", "state", "result")}
        # Every thrown die says how long ago it was thrown ("ago", ms), as DecisionDirector does: the page shows the same
        # moment of the same tumble as every other device, and a die thrown long ago at rest.
        now = time.time()
        ago = lambda rounds: [{"rolls": [{"seat": r["seat"], "value": r["value"], "ago": int((now - r.get("at", now)) * 1000) + self.dice_ago} for r in q["rolls"]]} for q in rounds]
        if out["result"] and out["result"].get("dice"):
            out["result"] = dict(out["result"], dice=ago(out["result"]["dice"]))
        if d["state"] == "cancelled" and d.get("why"):
            out["why"] = d["why"]                                # DecisionDirector.WriteDecision: why it was called off
        if d["shape"] == "ready":
            out.update(ready=sorted(d["ready"]), canDecline=bool(d.get("canDecline")), hold=bool(d.get("hold")), button=d.get("button", "Ready"),
                       waitingOn=[s for s in here if s not in d["ready"]] if d["state"] == "open" else [])
            if d["declinedBy"]:
                out["declinedBy"] = d["declinedBy"]
        else:
            out.update(options=d["options"], picks=[{"seat": s, "option": o} for s, o in sorted(d["picks"].items())], yourPick=d["picks"].get(2),
                       waitingOn=[s for s in here if s not in d["picks"]] if d["state"] == "open" else [])
            if d["state"] in ("roll", "rolling") and d.get("dice"):
                out.update(dice=ago(d["dice"]), tied=d.get("tied", []))      # DecisionDirector.WriteDecision: rounds so far, who rolls again
                if d.get("part") and d["state"] == "roll":
                    out["part"] = True                                   # the last of those rounds still has dice lying
            if d["state"] == "roll":
                out["held"] = self.held_now()                            # dice only the host throws: their players are away
        return out

    def close_later(self, d):
        self.later(self.linger_ms, lambda: setattr(self, "decision", None) if self.decision is d else None)

    def settle(self, d):
        """Called after every pick or ready change: resolve, roll, or keep waiting."""
        if self.decision is not d or d["state"] != "open":
            return
        here = self.present(d["shape"])
        if d["shape"] == "ready":
            if here and all(s in d["ready"] for s in here):
                d["state"] = "resolved"
                self.note("Everyone is ready: " + d.get("button", "Ready"))
                self.close_later(d)
            return
        if not here or any(s not in d["picks"] for s in here):
            return
        chosen = {d["picks"][s] for s in here}
        label = lambda o: next(x["label"] for x in d["options"] if x["id"] == o)
        if len(chosen) == 1:
            opt = chosen.pop()
            d["state"], d["result"] = "resolved", {"option": opt, "how": "single" if len(here) == 1 else "agreed", "winnerSeat": here[0] if len(here) == 1 else None, "dice": []}
            self.note("The party chose: " + label(opt))
            self.close_later(d)
            return
        votes = [d["picks"][s] for s in here]
        top = [o for o in chosen if votes.count(o) == max(votes.count(x) for x in chosen)]
        if len(top) == 1:            # the most votes win; the dice only settle a tie (Session.ResolveVote)
            d["state"], d["result"] = "resolved", {"option": top[0], "how": "majority", "winnerSeat": None, "dice": []}
            self.note("Most votes: %s (%d of %d)" % (label(top[0]), votes.count(top[0]), len(votes)))
            self.close_later(d)
            return
        d["state"] = "roll"          # waits for {type: "roll"} from any player; after a tie only from the tied players
        rounds, script, seats = [], list(self.dice_script or []), list(here)
        for _ in range(8):
            values = script.pop(0) if script else [self.rng.randint(1, 20) for _ in seats]
            rolls = [{"seat": s, "value": int(v)} for s, v in zip(seats, values)]
            rounds.append({"rolls": rolls})
            top = max(r["value"] for r in rolls)
            if sum(r["value"] == top for r in rolls) == 1:
                break
            seats = [r["seat"] for r in rolls if r["value"] == top]      # only the tied seats roll again
        # DecisionDirector.Roll: a press throws the dice of the players who are here (anyone's press on the first throw, a
        # tied player's after a tie); the die of a player who is away or played for is thrown by the host only. A round
        # is thrown once every die of it is; until then the view has the dice thrown so far ("part") and "held".
        shown, cast = [0], set()
        away = lambda n: n != 2 and any(p["seat"] == n and (p["state"] != "connected" or p["takeover"]) for p in self.seats_now(""))
        def lying():
            seats = [r["seat"] for r in rounds[shown[0]]["rolls"]] if shown[0] < len(rounds) else []
            if shown[0] > 0 and self.tied_only:
                seats = [n for n in seats if n in self.tied_only]
            return [n for n in seats if n not in cast]
        self.held_now = lambda: [n for n in lying() if away(n)] if self.decision is d and d["state"] == "roll" else []
        def go(seat=None):
            if self.decision is not d or d["state"] != "roll":
                return
            left = lying()
            here, held = [n for n in left if not away(n)], [n for n in left if away(n)]
            may = shown[0] == 0 or seat in [r["seat"] for r in rounds[shown[0]]["rolls"]] and (not self.tied_only or seat in self.tied_only)
            host = seat == 1 or seat == 2 and (self.takeover or self.you_host)
            if may and here:
                cast.update(here)
            elif host and held:
                cast.update(held)
            else:
                return
            for r in rounds[shown[0]]["rolls"]:
                if r["seat"] in cast:
                    r.setdefault("at", time.time())                  # when this die was thrown
            if lying():                                              # some dice still lie there: the round waits for them
                d.update(dice=rounds[:shown[0]] + [{"rolls": [r for r in rounds[shown[0]]["rolls"] if r["seat"] in cast]}], part=True, tied=lying() if shown[0] > 0 else [])
                return
            cast.clear()
            was_part, d["part"] = d.get("part"), False
            shown[0] += 1
            if shown[0] < len(rounds):                               # a tie: it lands, then the tied players roll again
                d.update(state="rolling", dice=rounds[:shown[0]], tied=[])
                self.later(self.roll_ms, lambda: d.update(state="roll", tied=lying()) if self.decision is d else None)
                return
            if not was_part:
                d.update(state="rolling", dice=[], tied=[])
            def land():
                if self.decision is not d:
                    return
                win = max(rounds[-1]["rolls"], key=lambda r: r["value"])["seat"]
                d["state"], d["result"] = "resolved", {"option": d["picks"][win], "how": "dice", "winnerSeat": win, "dice": rounds}
                self.note("The dice chose: " + label(d["picks"][win]))
                self.close_later(d)
            if was_part: land()                                      # as the hub does: the result at once, the page plays the last die
            else: self.later(self.roll_ms if shown[0] == 1 else 0, land)
        self.go = go

    def host_pick(self, d, seat, option):
        if d and d is self.decision and d["state"] == "open" and d["shape"] != "ready":
            d["picks"][seat] = option
            self.settle(d)

    def set_ready(self, d, seat, on):
        if d and d is self.decision and d["state"] == "open" and d["shape"] == "ready":
            (d["ready"].add if on else d["ready"].discard)(seat)
            self.settle(d)

    def host_decline(self, d, seat=1):
        if d and d is self.decision and d["state"] == "open":
            d["state"], d["declinedBy"] = "cancelled", seat
            self.close_later(d)

    def on_decision_msg(self, c, m):
        """vote / ready / decline / propose from the page. Returns (result or None, delay in seconds)."""
        self.log["decisions"].append(dict(m, at=round(time.time(), 3)))
        mid = str(m.get("id") or "")
        first = mid not in self.seen_ids
        self.seen_ids.add(mid)
        if self.dmode == "silent" or (self.dmode == "silent-once" and first):
            return None, 0
        if mid in self.results:
            return dict(self.results[mid], duplicate=True), 0
        code, text = self.judge_decision(c, m)
        res = {"type": "result", "id": mid, "code": code, "message": text or MESSAGES[code], "duplicate": False}
        self.results[mid] = res
        return res, self.ddelay_ms / 1000.0

    def judge_decision(self, c, m):
        kind, d = m.get("type"), self.decision
        if self.dmode == "failed":
            return "failed", "The game refused that order: the road is blocked."
        if self.dmode == "stale":
            return "stale", "That decision is already settled."
        if self.dmode not in ("ok", "silent", "silent-once"):
            return self.dmode, None
        if c.status != "seated" or not aid_ok(m):
            return "badRequest", None
        if kind == "propose":
            want = m.get("kind")
            allowed = (self.place or {}).get("canPropose", []) + (["retreat"] if self.in_combat and self.place else [])
            if want not in ("rest", "done", "retreat") or want not in allowed:
                return "invalidOption", "That cannot be suggested here."
            if d and d["state"] in ("open", "roll", "rolling"):
                return "busy", "Another decision is already open."
            self.open_decision(want, ready=[2])
            return "ok", None
        if not d or d["state"] != "open" or m.get("decision") != d["id"] or m.get("v") != d["v"]:
            return "stale", "That decision is already settled."
        if kind == "vote":
            if d["shape"] == "ready" or not any(o["id"] == m.get("option") for o in d["options"]):
                return "invalidOption", "That is not one of the choices."
            d["picks"][2] = m["option"]
            if self.dpartner in ("agree", "disagree") and 1 not in d["picks"] and not self.host_away:
                other = m["option"] if self.dpartner == "agree" else next(o["id"] for o in d["options"] if o["id"] != m["option"])
                self.later(self.dpartner_ms, lambda: self.host_pick(d, 1, other))
            self.settle(d)
            return "ok", None
        if kind == "ready":
            if d["shape"] != "ready" or not isinstance(m.get("ready"), bool):
                return "invalidOption", "That is not a ready check."
            self.set_ready(d, 2, m["ready"])
            return "ok", None
        if kind == "decline":
            if d["shape"] != "ready" or not d.get("canDecline"):
                return "invalidOption", "This cannot be declined."
            self.host_decline(d, 2)
            return "ok", None
        return "badRequest", None

    # ----- fight state -----
    def reset(self, lobby=False):
        self.heroes = [
            {"id": 271, "name": "Vann", "cls": "Highwayman", "owner": 2, "rank": 2, "alive": True, "hp": 35, "hpMax": 35, "stress": 0},
            {"id": 274, "name": "Odile", "cls": "Plague Doctor", "owner": 2, "rank": 3, "alive": True, "hp": 22, "hpMax": 28, "stress": 3},
            {"id": 269, "name": "Garrick", "cls": "Man-at-Arms", "owner": 1, "rank": 1, "alive": True, "hp": 41, "hpMax": 44, "stress": 1},
            {"id": 276, "name": "Sister Maud", "cls": "Vestal", "owner": 1, "rank": 4, "alive": True, "hp": 30, "hpMax": 30, "stress": 0},
        ]
        self.enemies = [
            {"id": 279, "name": "Lost Soul", "rank": 1, "alive": True, "hp": 13, "hpMax": 13},
            {"id": 280, "name": "Cultist Brawler", "rank": 2, "alive": True, "hp": 22, "hpMax": 22},
            {"id": 281, "name": "Bone Archer", "rank": 3, "alive": True, "hp": 15, "hpMax": 15},
        ]
        self.order = [271, 279, 269, 274, 280, 276, 281]
        self.idx, self.round = 0, 1
        self.notices = []
        self.in_combat = not lobby
        self.turn = {"v": self.bump(), "phase": "idle"}
        self.deadline = None
        if lobby:
            self.note("The party is on the road")
        else:
            self.note("A fight begins")
            self.start_turn()

    def bump(self):
        self.v += 1
        return self.v

    def note(self, text):
        self.notices.append({"v": self.bump(), "text": text})
        del self.notices[:-20]

    def unit(self, uid):
        return next((u for u in self.heroes + self.enemies if u["id"] == uid), None)

    def is_hero(self, uid):
        return any(h["id"] == uid for h in self.heroes)

    def skills_for(self, hero):
        foes = [e for e in self.enemies if e["alive"]]
        allies = [h for h in self.heroes if h["alive"]]
        def foe(*ranks, corpses=False):
            return [e["id"] for e in self.enemies if e["rank"] in ranks and (e["alive"] or (corpses and not e.get("gone")))]
        others = [h["id"] for h in allies if h["id"] != hero["id"]]
        if hero["id"] == 271:
            return [
                {"id": "hwm_wicked_slice", "name": "Wicked Slice", "kind": "skill", "targets": foe(1, 2, corpses=True)},
                {"id": "hwm_pistol_shot", "name": "Pistol Shot", "kind": "skill", "targets": foe(2, 3, 4)},
                {"id": "hwm_take_aim", "name": "Take Aim", "kind": "skill", "targets": [hero["id"]]},
                {"id": "hwm_move", "name": "Move", "kind": "move", "targets": others},
            ]
        return [
            {"id": "pd_noxious_blast", "name": "Noxious Blast", "kind": "skill", "targets": foe(1, 2, 3)},
            {"id": "pd_blinding_gas", "name": "Blinding Gas", "kind": "skill", "targets": foe(3, 4)},
            {"id": "pd_battlefield_medicine", "name": "Battlefield Medicine", "kind": "skill", "targets": [h["id"] for h in allies]},
            {"id": "combat_healing_salve", "name": "Healing Salve", "kind": "item", "targets": [h["id"] for h in allies]},
            {"id": "pd_move", "name": "Move", "kind": "move", "targets": others},
        ]

    # ----- turn machine -----
    def after(self, ms, fn):
        self.deadline, self.next_fn = time.time() + ms / 1000.0 / self.speed, fn

    def tick(self):
        with self.lock:
            if self.hold or self.deadline is None or time.time() < self.deadline:
                return
            self.step()

    def step(self):
        fn, self.deadline, self.next_fn = self.next_fn, None, None
        if fn:
            fn()
            self.broadcast()

    def start_turn(self):
        live = [i for i in self.order if (self.unit(i) or {}).get("alive")]
        if not any(e["alive"] for e in self.enemies):
            self.in_combat = False
            self.turn = {"v": self.bump(), "phase": "idle"}
            self.note("Victory. The road goes on")
            self.after(6000, lambda: self.reset(False))
            return
        self.order = live
        if self.idx >= len(self.order):
            self.idx, self.round = 0, self.round + 1
            self.note("Round %d" % self.round)
        actor = self.unit(self.order[self.idx])
        hero = self.is_hero(actor["id"])
        owner = actor.get("owner", 0)
        self.turn = {"v": self.bump(), "phase": "choose" if hero else "enemy", "actor": actor["id"], "actorName": actor["name"],
                     "actorIsHero": hero, "owner": owner, "ownerName": {1: "Host", 2: "You"}.get(owner, "")}
        self.deadline = None
        self.push_extras()
        if not hero:
            self.after(2000, self.enemy_act)
        elif owner == 1 and not self.takeover:
            self.after(3000, self.partner_act)

    def advance(self):
        self.idx += 1
        self.start_turn()

    def set_acting(self, then):
        self.turn = dict(self.turn, phase="acting")
        self.after(1500, then)

    def partner_act(self):
        actor = self.unit(self.turn["actor"])
        foes = [e for e in self.enemies if e["alive"]]
        target = self.rng.choice(foes)
        self.set_acting(lambda: (self.hit(actor, target, "strikes"), self.advance()))

    def enemy_act(self):
        actor = self.unit(self.turn["actor"])
        target = self.rng.choice([h for h in self.heroes if h["alive"]])
        dmg = self.rng.randint(3, 6)
        target["hp"] = max(1, target["hp"] - dmg)
        target["stress"] = min(10, target["stress"] + self.rng.randint(1, 2))
        self.note("%s hit %s for %d" % (actor["name"], target["name"], dmg))
        self.advance()

    def hit(self, actor, target, verb):
        dmg = self.rng.randint(4, 8)
        target["hp"] = max(0, target["hp"] - dmg)
        self.note("%s %s %s for %d" % (actor["name"], verb, target["name"], dmg))
        if not target["alive"]:                      # hitting a corpse clears it and the line closes up
            target["gone"], target["rank"] = True, 0
            self.note("%s cleared a corpse" % actor["name"])
            for n, e in enumerate([e for e in sorted(self.enemies, key=lambda e: e["rank"]) if not e.get("gone")]):
                e["rank"] = n + 1
        elif target["hp"] == 0:
            self.note("%s is slain" % target["name"])
            self.make_corpse(target)

    def make_corpse(self, e):
        # Like the game: the body keeps its rank until cleared.
        e.update(alive=False, hp=4, hpMax=6, name="Corpse")

    def apply(self, actor, skill, target):
        if skill is None:
            self.note("%s passed" % actor["name"])
        elif skill["kind"] == "move":
            actor["rank"], target["rank"] = target["rank"], actor["rank"]
            self.note("%s swapped places with %s" % (actor["name"], target["name"]))
        elif self.is_hero(target["id"]):
            if target["id"] != actor["id"] or skill["kind"] == "item" or "medicine" in skill["id"]:
                target["hp"] = min(target["hpMax"], target["hp"] + 5)
            self.note("%s used %s on %s" % (actor["name"], skill["name"], "self" if target["id"] == actor["id"] else target["name"]))
        else:
            self.hit(actor, target, "used %s on" % skill["name"])
        self.advance()

    # ----- views -----
    def view_for(self, c):
        t = dict(self.turn)
        if t["phase"] == "choose":
            owner = t.get("owner")
            t["youMayAct"] = (owner == 2 and not self.me_taken) or self.takeover
            t["canPass"] = True
            if t.get("owner"):
                t["skills"] = self.skills_for(self.unit(t["actor"]))
        else:
            t["youMayAct"] = False
        if t.get("owner") == 2:
            t["ownerName"] = c.name
        def pic(key, item):
            late_ok = self.late_icons or self.round >= 2
            return dict(item, icon=ICON_FOR[key]) if key in ICON_FOR and (key not in LATE_ICONS or late_ok) else dict(item)
        if "skills" in t:
            t["skills"] = [pic(s["id"], s) for s in t["skills"]]
        legal = {i for s in t.get("skills", []) for i in s["targets"]}
        # Top-level v is a combined revision (hp + turn + notices), not turn.v; corpses appear only when targetable.
        heroes = [pic(h["id"], h) for h in self.heroes]
        extra = {}
        if not self.legacy:      # an older server sends none of the version 2 fields
            for h in heroes:
                h["sheet"] = self.sheet_out(h["id"])
            extra = {"manage": self.manage_state(), "bag": self.bag_out()}
            if self.bulk:        # a deliberately heavy view: 30 extra skills with long texts per hero, padded to about 60 KB
                for h in heroes:
                    h["sheet"]["skills"] += [skill("filler_%d_%d" % (h["id"], n), "Filler Skill %d" % n, False, ("Long description. " * 17)[:300])
                                             for n in range(30)]
                extra["padding"] = "x" * max(0, 60000 - len(json.dumps(heroes)) - 6000)
        view = dict(extra, **{"type": "view", "v": self.v * 7 + sum(u["hp"] for u in self.heroes + self.enemies), "you": {"seat": 2, "name": c.name, "isHost": self.takeover or self.you_host},
                "seats": self.seats_now(c.name),
                "asks": [dict(a, answer=self.unit(a["hero"])["owner"] == 2) for a in self.asks],
                "inCombat": self.in_combat, "round": self.round,
                "heroes": heroes,
                "enemies": [pic(e["id"], {k: x for k, x in e.items() if k != "gone"}) for e in self.enemies if e["alive"] or e["id"] in legal],
                "order": [i for i in self.order if (self.unit(i) or {}).get("alive")] if self.in_combat else [],
                "turn": t, "notices": list(self.notices), "someFutureField": {"ignored": True}})
        if self.decision:
            view["decision"] = self.decision_out()
        if self.bag_over is not None:     # DecisionDirector.WriteView: the game opened the bag because it is too full to drive
            view["bagOver"] = self.bag_over
            if self.bag_over: view["hostScreen"] = "bag"
        if self.place:
            view["place"] = dict(self.place, canPropose=["retreat"]) if self.in_combat else self.place
        return view

    # Pretend game texts for tokens, as the game's inspect view words them (the page shows them as the game's own).
    TOKEN_TEXT = {"Block": "Receive 50% less damage from the next attack.", "Blind": "50% chance for the next attack to miss.",
                  "Combo": "Some skills are stronger against a target with Combo.", "Bleed": "Take damage at the start of each turn."}

    def unit_out(self, u):
        lines = ["%s%s: %s" % (q["name"], " x%d" % q["n"] if q.get("n", 1) > 1 else "", self.TOKEN_TEXT.get(q["name"], ""))
                 if self.TOKEN_TEXT.get(q["name"]) else q["name"] for q in u.get("status", [])]
        return {"type": "unit", "id": u["id"], "speed": "5", "lines": lines, "skills": [] if self.is_hero(u["id"]) else ["Rend: 3-5 damage"],
                "resists": [{"label": x, "value": "%d%%" % n} for x, n in (("Bleed", 30), ("Blight", 20), ("Burn", 10), ("Stun", 40),
                                                                       ("Move", 40), ("Debuff", 30), ("Disease", 20), ("Deathblow", 67))]}

    def broadcast(self):
        for c in list(self.conns):
            if c.status == "seated":
                c.send(self.view_for(c))

    # ----- messages from the page -----
    def on_hello(self, c, m):
        token, name = str(m.get("token") or ""), str(m.get("name") or "Guest")[:24]
        entry = {"token": token, "name": name, "known": token in self.devices, "wire": self.wire, "conn": id(c) % 1000000,
                 "signalSeen": m.get("signalSeen"), "claim": m.get("claim"), "device": m.get("device"),
                 "extra": sorted(k for k in m if k not in HELLO_KEYS)}   # anything a hello has no business carrying
        self.log["hellos"].append(entry)
        if c.chan:
            entry["peer_ok"] = m.get("peer") == c.chan.local_id()
            if not entry["peer_ok"]:                         # a replayed recording would fail here
                c.close(1008)
                return
            c.helloed = True
        c.name = name
        c.role = entry["role"] = "watch" if c.chan and m.get("role") == "watch" else ""
        if token in self.devices:
            c.token = token
            self.devices[token] = name
            self.seat(c)
            return
        stale = ""
        if c.chan and m.get("claim") and c.role != "watch":   # the host code, as the hub does it (Coop/Hub/HostClaim.cs)
            if self.host_claim and m.get("claim") == self.host_claim:
                self.host_claim = ""
                c.token = base64.b16encode(os.urandom(12)).decode().lower()
                c.status = "pending"
                self.welcome(c, "pending", c.token, "Confirm on the PC: press \"Yes, That's Me\" at the top of the F8 panel.", hostClaim=True)
                return                                       # no auto-approve: the host confirms with /ctl?approve=1
            stale = "That host controller QR code has expired or was already used, so this phone joins like a player. "
        c.token = base64.b16encode(os.urandom(12)).decode().lower()
        if self.reject:
            c.status = "rejected"
            self.welcome(c, "rejected", c.token, self.reject_msg or "The host refused this device.")
            return
        c.status = "pending"
        self.welcome(c, "pending", c.token, stale + ("Unknown device: a new join request was made." if token else "Waiting for the host."))
        if self.approve_ms >= 0:
            threading.Timer(self.approve_ms / 1000.0, self.approve, [c]).start()

    def welcome(self, c, status, token, message=None, **more):
        w = dict({"type": "welcome", "status": status, "token": token, "seat": 2 if status == "seated" else 0, "name": c.name,
                  "protocol": 3 if c.chan else 1}, **more)
        if message:
            w["message"] = message
        if c.chan:
            w["echo"] = BAD_ID if self.bad_echo else c.chan.peer_id()
        c.send(w)

    def approve(self, c=None):
        with self.lock:
            for x in ([c] if c else list(self.conns)):
                if x.status == "pending" and x.alive:
                    self.devices[x.token] = x.name
                    self.seat(x)

    def seat(self, c):
        if getattr(c, "role", "") == "watch":                # a watcher: no seat, no view, only the screen share
            c.status = "watch"
            self.welcome(c, "watch", c.token)
            self.sh.push(self)
            return
        c.status = "seated"
        self.welcome(c, "seated", c.token)
        c.send(self.view_for(c))
        self.push_extras(c)
        self.sh.tell(c)

    # ----- table extras: what CoopHub's Hub/Signals.cs, Dibs.cs, and Wishlist.cs send -----
    SEAT_NAMES = {1: "Host", 2: "Quinn"}

    def push_extras(self, only=None):
        if self.legacy:
            return
        bag = {"%d:%s" % (n, it["id"]): it for n, it in enumerate(self.bag)}
        self.dibs = {k: v for k, v in self.dibs.items() if k in bag and v}
        dibs = {"type": "dibs", "items": [{"key": k, "id": bag[k]["id"], "name": bag[k]["name"], "seats": v, "names": [self.SEAT_NAMES.get(x, "?") for x in v],
                                          "yours": 2 in v} for k, v in self.dibs.items()]}
        wl = {"type": "wishlist", "lists": [{"seat": seat, "name": self.SEAT_NAMES.get(seat, "?"), "yours": seat == 2, "items": [{"id": i, "name": n} for i, n in items]}
                                            for seat, items in sorted(self.wishes.items()) if items]}
        for c in ([only] if only else list(self.conns)):
            if c.status == "seated":
                for m in (dibs, wl, self.selling_out(), self.drop_out()):
                    c.send(m)

    # ----- selling from the shared bag: what Hub/Selling.cs sends and answers -----
    SELL_PRICES = {"trinket_sharpening_stone": 12, "combat_laudanum": 4, "inn_whiskey": 3}

    def selling_out(self):
        if not self.selling:
            return {"type": "selling", "open": False}
        if self.selling == "stuck":
            return {"type": "selling", "open": True, "where": "", "may": False, "stuck": True, "title": "The Shared Screen needs a click",
                    "why": "Selling could not be read. Sell on the Shared Screen", "items": []}
        may = self.selling != "hostonly"
        items = [{"key": "%d:%s" % (n, it["id"]), "id": it["id"], "qty": it["qty"], "price": self.SELL_PRICES[it["id"]] * it["qty"], "cur": "relics", "money": "Relics"}
                 for n, it in enumerate(self.bag) if it["id"] in self.SELL_PRICES]
        return {"type": "selling", "open": True, "where": "shop" if self.selling == "shop" else "inn", "may": may, "stuck": False,
                "why": "" if may else "Only the host sells while spending is host-only", "items": items}

    def on_sell(self, c, m):
        self.log["extras"].append(dict(m, at=round(time.time(), 3)))
        out = self.selling_out()
        if not out["open"]:
            return self.note_to(c, "sell", False, "Nobody is buying here")
        if not out["may"]:
            return self.note_to(c, "sell", False, out["why"])
        o = next((x for x in out["items"] if x["key"] == m.get("key")), None)
        if not o:
            return self.note_to(c, "sell", False, "That item is no longer in the bag")
        if o["qty"] != m.get("qty") or o["price"] != m.get("price"):
            return self.note_to(c, "sell", False, "The price changed. Look again before selling")
        it = self.bag.pop(int(o["key"].split(":")[0]))
        relics = next(x for x in self.currencies if x["id"] == "relics")
        relics["amount"] += o["price"]
        text = "Quinn sold " + ("%d × " % it["qty"] if it["qty"] > 1 else "") + it["name"] + " for %d Relics" % o["price"]
        self.note(text)
        self.note_to(c, "sell", True, text)
        self.broadcast()
        self.push_extras()

    # ----- "Drop from bag": what Hub/Dropping.cs sends and answers -----
    DROP_KEEP = {"stagecoach_wheel_spikes": "This is the last trophy, and the coach needs one"}

    def drop_out(self):
        have = lambda i: sum(x["qty"] for x in self.bag if x["id"] == i)
        for l in list(self.drops):
            l["have"] = have(l["id"])
            if l["n"] > l["have"]: l["n"] = l["have"]; self.drop_votes = []; self.drop_stamp += 1
            if not l["n"]: self.drops.remove(l)
        return {"type": "drop", "open": True, "why": self.drop_why, "stamp": self.drop_stamp, "need": 2, "of": 2, "busy": False, "votes": sorted(self.drop_votes),
                "keep": [{"id": k, "why": v} for k, v in self.DROP_KEEP.items() if have(k)], "items": self.drops}

    def push_drop(self):
        for c in list(self.conns):
            if c.status == "seated": c.send(self.drop_out())

    def drop_say(self, seat, m):
        """-> None, or why not."""
        i, n, verb = m.get("item"), int(m.get("n", 1)), m.get("verb")
        l = next((x for x in self.drops if x["id"] == i), None)
        if verb == "add":
            it = next((x for x in self.bag if x["id"] == i), None)
            if not it: return "That item is no longer in the bag"
            if not l:
                l = {"id": i, "name": it["name"], "n": 0, "have": 0, "by": seat}
                self.drops.append(l)
            l["n"] += n
            self.drop_out()
        elif verb == "take" and l:
            l["n"] -= n
            if l["n"] <= 0: self.drops.remove(l)
        elif verb == "vote":
            if m.get("list") != self.drop_stamp: return "The list just changed. Have another look"
            if seat not in self.drop_votes: self.drop_votes.append(seat)
            if len(self.drop_votes) >= 2:
                gone = ", ".join(x["name"] + (" x%d" % x["n"] if x["n"] > 1 else "") for x in self.drops)
                for x in self.drops:
                    for b in [b for b in self.bag if b["id"] == x["id"]]:
                        k = min(b["qty"], x["n"]); b["qty"] -= k; x["n"] -= k
                self.bag = [b for b in self.bag if b["qty"] > 0]
                self.drops = []; self.drop_votes = []; self.drop_stamp += 1
                self.note("Dropped: " + gone)
                self.broadcast()
            return None
        elif verb == "wait": self.drop_votes = []; return None
        self.drop_votes = []; self.drop_stamp += 1
        return None

    def on_drop(self, c, m):
        self.log["extras"].append(dict(m, at=round(time.time(), 3)))
        why = self.drop_say(2, m)
        self.note_to(c, "drop", why is None, why or "")
        self.push_drop()

    def note_to(self, c, about, ok, text):
        c.send({"type": "addonnote", "about": about, "ok": ok, "text": text})

    def on_extra(self, c, m):
        """signal / dibs / wish. Returns nothing; answers with addonnote and pushes state."""
        self.log["extras"].append(dict(m, at=round(time.time(), 3)))
        kind, now = m.get("type"), time.time()
        if kind == "signal":
            self.sig_times = [t for t in self.sig_times if now - t < 5]
            if len(self.sig_times) >= 3:
                return self.note_to(c, "signal", False, "Easy there: wait a moment before the next one.")
            if m.get("to") == 2:
                return self.note_to(c, "signal", False, "That is your own seat.")
            self.sig_times.append(now)
            return self.note_to(c, "signal", True, "Sent.")
        if kind == "dibs":
            key = m.get("item")
            if not any("%d:%s" % (n, it["id"]) == key for n, it in enumerate(self.bag)):
                return self.note_to(c, "dibs", False, "That item is no longer in the bag.")
            seats = self.dibs.setdefault(key, [])
            if m.get("on") is not False and 2 not in seats:
                seats.append(2)
            elif m.get("on") is False and 2 in seats:
                seats.remove(2)
            self.note_to(c, "dibs", True, "Dibs called." if m.get("on") is not False else "Dibs released.")
            return self.push_extras()
        if kind == "wish":
            items = self.wishes.setdefault(2, [])
            items[:] = [x for x in items if x[0] != m.get("item")]
            if m.get("on") is not False:
                items.append((str(m.get("item")), str(m.get("name") or m.get("item"))))
            self.note_to(c, "wish", True, "On your wishlist." if m.get("on") is not False else "Taken off your wishlist.")
            return self.push_extras()

    def on_act(self, c, m):
        """Returns (result or None, delay in seconds)."""
        self.log["acts"].append(dict(m, at=round(time.time(), 3)))
        aid = str(m.get("id") or "")
        first = aid not in self.seen_ids
        self.seen_ids.add(aid)
        if self.mode == "silent" or (self.mode == "silent-once" and first):
            return None, 0
        if aid in self.results:
            return dict(self.results[aid], duplicate=True), 0
        code, skill, target = self.judge(c, m)
        res = {"type": "result", "id": aid, "code": code, "message": MESSAGES[code], "duplicate": False}
        self.results[aid] = res
        if code == "ok":
            actor = self.unit(self.turn["actor"])
            self.set_acting(lambda: self.apply(actor, skill, target))
        return res, self.delay_ms / 1000.0

    def judge(self, c, m):
        if self.mode not in ("ok", "silent", "silent-once"):
            return self.mode, None, None
        t = self.turn
        if c.status != "seated" or not aid_ok(m):
            return "badRequest", None, None
        if m.get("v") != t["v"]:
            return "stale", None, None
        if t["phase"] != "choose":
            return "nothingToDecide", None, None
        if m.get("hero") != t["actor"] or not (t.get("owner") == 2 or self.takeover):
            return "notYours", None, None
        if m.get("kind") == "pass":
            return "ok", None, None
        skill = next((s for s in self.skills_for(self.unit(t["actor"])) if s["id"] == m.get("skill")), None)
        if m.get("kind") != "skill" or not skill or m.get("target") not in skill["targets"]:
            return "invalidOption", None, None
        return "ok", skill, self.unit(m["target"])

    # ----- test / fault control -----
    def ctl(self, q):
        """Keys: mode=<one of MODES>  delay=<ms>  speed=<x>  hold=0|1  takeover=0|1  reject=0|1  rejectmsg=<text> (said with 'rejected')  approve=1  step=1
        goto=lobby|fight|partner|enemy|hero:<id>   corpse=<enemy id>   kill=<hero id>   lateicons=0|1
        mmode=<one of MODES, for 'manage'>  mdelay=<ms>  manage=auto|open|closed  legacy=0|1 (no version 2 fields)
hostclaim=<22-character code|off> (the HOST CONTROLLER QR's one-time code)  badecho=0|1  badsid=0|1  badframe=1  refuse=403|1008|deaf|full|4503|off (deaf = hang up without answering, like a host that is not there; full = the relay's 503 for a full room)  newkey=1  bulk=0|1
decide=<fork|fork2|node|region|confession|shrine|empty|rest|embark|retreat|done|off>  hostpick=<option>  hostready=0|1  hostdecline=1
        hostdecide=<option>  calloff=<why>  gamerefused=<why>  dupstack=<item id>  metaken=0|1 (the host plays the page's heroes)  youhost=0|1 (the page is told it is the host)  tiedonly=<seats, e.g. 1 or 1,3|off> (who is named as tied after a dice tie)  hostaway=0|1  hostquiet=0|1 (phone quiet, still waited for)  seat3=0|1  seat3pick=<option>  seat3ready=0|1  dice=7:7,14:9  rollms=<ms>  linger=<ms>
        place=<inn|hospital|hoarder|road|off>  dmode=<one of MODES>  ddelay=<ms>  dpartner=none|agree|disagree|decline  dpartnerms=<ms>
        partner=1 (the host changes its own hero)  itemsopen=0|1  lockitem=<item id|empty>  resetparty=1   drop=1 (cut every line; 2 = all but the share page)   bye=<text>   garbage=1   forget=1 (forget devices)   newlink=1 (the host's New Link: new key, devices kept)   newkey=1 (a new game launch: new key, devices forgotten)
        hostdibs=<bag key>  hostwish=<id>:<name>  extrasreset=1  selling=inn|shop|stuck|hostonly|off
        code=<8 code characters>|off (a live typed code for the room page /g/<ROOM>/ and the home page /, room 'home')
        note=<text> (a log line)  stress=<id>:<n>  door=<id>:0|1  mark=<id>:<name>:<tone>:<n> (mark=<id> clears)
        clear=1 (empty the log)"""
        with self.lock:
            for k, v in q.items():
                if k == "mode" and v in MODES: self.mode = v
                elif k == "delay": self.delay_ms = int(v)
                elif k == "speed": self.speed = max(0.1, float(v))
                elif k in ("hold", "takeover", "reject"): setattr(self, k, v == "1")
                elif k == "decide": self.open_decision(v)             # fork, fork2, node, region, confession, shrine, empty, rest, embark, retreat, done, off
                elif k == "hostpick": self.host_pick(self.decision, 1, v)
                elif k == "seat3pick": self.host_pick(self.decision, 3, v)
                elif k == "seat4pick": self.host_pick(self.decision, 4, v)
                elif k == "seat4":
                    self.seat4 = v == "1"
                    if self.decision: self.settle(self.decision)
                elif k == "hostready": self.set_ready(self.decision, 1, v == "1")
                elif k == "seat3ready": self.set_ready(self.decision, 3, v == "1")
                elif k == "hostdecline": self.host_decline(self.decision)
                elif k == "hostdecide" and self.decision and self.decision["state"] == "open":
                    d = self.decision
                    d["state"], d["result"] = "resolved", {"option": v, "how": "host", "winnerSeat": 1, "dice": []}
                    self.close_later(d)
                elif k == "calloff" and self.decision and self.decision["state"] in ("open", "roll", "rolling"):   # the host calls it off, with the reason
                    d = self.decision
                    d.update(state="cancelled", result=None, why=v)
                    self.close_later(d)
                elif k == "gamerefused" and self.decision and self.decision["state"] == "open" and self.decision["shape"] != "ready":   # agreed, but the game said no
                    d = self.decision
                    d["state"], d["result"] = "resolved", {"option": d["options"][0]["id"], "how": "agreed", "winnerSeat": None, "dice": [],
                                                           "text": "The game refused: " + v + " The host decides on the Shared Screen."}
                    self.close_later(d)
                elif k == "rejectmsg":
                    self.reject_msg = v
                elif k == "youhost":
                    self.you_host = v == "1"
                elif k == "tiedonly":
                    self.tied_only = [int(x) for x in v.split(",") if x.isdigit()]
                elif k == "heroask":                      # heroask=<hero>:<seat>: that seat asks for the hero; empty = none open
                    self.asks = [{"id": 800 + i, "hero": int(x.split(":")[0]), "from": int(x.split(":")[1])} for i, x in enumerate(v.split(",")) if x]
                elif k == "hostmove":                     # hostmove=<hero>:<seat>: the host moves it after this turn; <hero>:0 = not any more
                    u, to = self.unit(int(v.split(":")[0])), int(v.split(":")[1])
                    u.pop("next", None); u.pop("nextHost", None)
                    if to: u["next"], u["nextHost"] = to, True
                elif k == "heroto":                       # heroto=<hero>:<seat>: it is theirs now (someone else said so)
                    self.give_hero(self.unit(int(v.split(":")[0])), int(v.split(":")[1]))
                elif k == "metaken":
                    self.me_taken = v == "1"
                    self.broadcast()
                elif k == "dupstack":                            # a second, separate stack of something already in the bag
                    self.bag.append(dict(next(b for b in self.bag if b["id"] == v), qty=3))
                    self.broadcast()
                elif k in ("hostaway", "hostquiet", "seat3", "hostplayed"):
                    setattr(self, {"hostaway": "host_away", "hostquiet": "host_quiet", "seat3": "seat3", "hostplayed": "host_played"}[k], v == "1")
                    if k == "seat3": self.s3 = {"state": "connected", "takeover": False}
                    if self.decision: self.settle(self.decision)
                elif k == "dice": self.dice_script = [[int(x) for x in r.split(":")] for r in v.split(",")] if v else None   # "7:7,14:9" = a tie, then 14 against 9
                elif k == "rollms": self.roll_ms = int(v)
                elif k == "diceago": self.dice_ago = int(v)
                elif k == "diceart": self.dice_art = v != "0"
                elif k == "hostroll" and self.decision and self.decision["state"] == "roll": self.go(1)   # the host presses Roll (seat 1)
                elif k == "linger": self.linger_ms = int(v)
                elif k == "place": self.place = PLACES.get(v)
                elif k == "dropsay": self.drop_say(1, json.loads(v)); self.push_drop()      # the host presses something in "Drop from bag"
                elif k == "dropwhy": self.drop_why = v; self.drop_votes = []; self.push_drop()
                elif k == "bagover": self.bag_over = int(v) if v else None
                elif k == "combat": self.in_combat = v == "1"           # the fight is over (or back on) without the mock's own reset
                elif k == "dmode" and v in MODES: self.dmode = v
                elif k == "ddelay": self.ddelay_ms = int(v)
                elif k == "dpartner" and v in ("none", "agree", "disagree", "decline"): self.dpartner = v
                elif k == "dpartnerms": self.dpartner_ms = int(v)
                elif k == "hostclaim": self.host_claim = "" if v in ("", "off") else v
                elif k in ("badecho", "badsid", "bulk"):
                    setattr(self, {"badecho": "bad_echo", "badsid": "bad_sid", "bulk": "bulk"}[k], v == "1")
                    if k == "bulk": self.broadcast()
                elif k == "refuse" and v in ("", "off", "403", "1008", "deaf", "full", "4503"): self.refuse = "" if v == "off" else v   # full: the relay's 503 "full" for a good link
                elif k == "badframe":                            # a frame that does not open, in the middle of a session
                    for c in list(self.conns):
                        c.send_raw((c.chan.seal("{}")[:-2] + "AA") if c.chan else "{not json")
                elif k == "code":                                # typed code: a new one replaces the old, tries start at 0
                    self.code, self.code_wrong = (None if v == "off" else v), 0
                elif k == "newlink":                             # the host's New Link (CoopHub.RotateKey): a new key, devices and seats kept
                    self.key = sealed.new_key()
                    for c in list(self.conns):
                        if c is self.sh.share_conn: continue     # the host's own screen share page carries on
                        c.send({"type": "bye", "message": "The host made a new link. Ask the host for it."})
                        c.close()
                elif k == "newkey":                              # like a new game launch: new link, old devices forgotten
                    self.key = sealed.new_key()
                    self.devices.clear()
                    for c in list(self.conns):
                        if v != "2" or not getattr(c, "share", False): c.close()
                elif k == "shareblock": self.sh.block = v == "1"           # screen share: drop every network candidate
                elif k == "sharekick": self.sh.kick(self, None if v in ("", "all") else int(v))
                elif k == "sharequality" and self.sh.share_conn: self.sh.share_conn.send({"type": "quality", "q": v})   # as F8's quality chooser
                elif k == "mmode" and v in MODES: self.mmode = v
                elif k == "mdelay": self.mdelay_ms = int(v)
                elif k == "manage" and v in ("auto", "open", "closed"):
                    self.manage_force = v
                    self.broadcast()
                elif k == "legacy":
                    self.legacy = v == "1"
                    self.broadcast()
                elif k == "partner": self.partner_manage()
                elif k == "itemsopen":
                    self.items_open = v == "1"
                    self.broadcast()
                elif k == "lockitem":                            # item id, or "" to unlock everything
                    Game.LOCKED = (v,) if v else ()
                    self.broadcast()
                elif k == "resetparty":
                    self.reset_party()
                    self.broadcast()
                elif k == "lateicons":
                    self.late_icons = v == "1"
                    self.broadcast()
                elif k == "approve": self.approve()
                elif k == "forget": self.devices.clear()
                elif k == "clear":
                    for item in self.log.values(): del item[:]
                elif k == "step": self.step()
                elif k == "corpse" and self.unit(int(v)): self.make_corpse(self.unit(int(v)))
                elif k == "kill" and self.unit(int(v)): self.unit(int(v)).update(alive=False, hp=0)
                elif k == "goto": self.goto(v)
                # comfort, glossary and hero-moment checks: a log line, stress, Death's Door and token marks on one unit
                elif k == "hostdibs":                            # the pretend host calls dibs on a bag key
                    self.dibs.setdefault(v, [])
                    if 1 not in self.dibs[v]: self.dibs[v].insert(0, 1)
                    self.push_extras()
                elif k == "hostwish":                            # <item id>:<name>
                    i, _, n = v.partition(":")
                    self.wishes.setdefault(1, []).append((i, n or i))
                    self.push_extras()
                elif k == "selling":                             # selling from the shared bag (Hub/Selling.cs)
                    self.selling = None if v == "off" else v
                    self.push_extras()
                elif k == "extrasreset":
                    self.sig_times, self.dibs, self.wishes = [], {}, {}
                    self.push_extras()
                elif k == "at":                                  # <seat>:<name>;<seat>:<name>... what players point at (Pointers.Json); off = nothing
                    marks = [] if v == "off" else [{"seat": int(x.split(":", 1)[0]), "name": x.split(":", 1)[1]} for x in v.split(";") if ":" in x]
                    for c in list(self.conns):
                        if c.status == "seated": c.send({"type": "at", "marks": marks, "rooms": [], "picked": ""})
                elif k == "note":
                    self.note(v)
                    self.broadcast()
                elif k in ("stress", "door", "mark"):                # stress=<id>:<n>  door=<id>:0|1  mark=<id>:<name>:<good|bad|neutral|dot>:<n> (mark=<id> clears)
                    parts = v.split(":")
                    u = self.unit(int(parts[0]))
                    if u and k == "stress": u["stress"] = int(parts[1])
                    elif u and k == "door":
                        if parts[1] == "1": u["deathsDoor"] = True
                        else: u.pop("deathsDoor", None)
                    elif u and len(parts) >= 4: u.setdefault("status", []).append({"name": parts[1], "tone": parts[2], "n": int(parts[3])})
                    elif u: u.pop("status", None)
                    self.bump()
                    self.broadcast()
                elif k == "tell":                                # any one message, as JSON
                    for c in list(self.conns): c.send(json.loads(v))
                elif k == "garbage":
                    for c in list(self.conns):
                        c.send({"type": "confetti", "amount": 9})
                        c.send({"type": "view", "v": 1, "you": 7, "heroes": "nope", "turn": [1]})
                        c.send({"type": "view", "you": {"seat": 2}, "turn": 5})
                elif k == "bye":
                    for c in list(self.conns):
                        c.send({"type": "bye", "message": v or "The host closed this controller."})
                        c.close()
                elif k == "drop":
                    for c in list(self.conns):
                        if v != "2" or not getattr(c, "share", False): c.close()
            if any(k in q for k in ("decide", "hostpick", "seat3pick", "hostready", "seat3ready", "hostdecline", "hostdecide", "calloff", "gamerefused", "hostaway", "hostquiet", "hostplayed", "hostroll", "seat3", "seat4", "seat4pick", "place", "bagover", "combat", "youhost", "tiedonly", "metaken")):
                self.broadcast()
            return {"mode": self.mode, "hold": self.hold, "turn": self.turn, "conns": len(self.conns), "v": self.v, "manage": self.manage_state(),
                    "decision": self.decision_out(), "key": sealed.key_text(self.key), "kid": sealed.key_id(self.key), "wire": self.wire,
                    "sharekey": sealed.key_text(self.sh.share_key), "resumed": self.sh.resumed, "dropstamp": self.drop_stamp}

    def goto(self, where):
        if where == "lobby":
            self.reset(True)
        elif where == "fight":
            self.reset(False)
        else:
            if not self.in_combat:
                self.reset(False)
            want = None
            for n, uid in enumerate(self.order):
                u = self.unit(uid)
                if (where == "enemy" and not self.is_hero(uid)) or (where == "partner" and u.get("owner") == 1) \
                        or where == "hero:%d" % uid:
                    want = n
                    break
            if want is not None:
                self.idx = want
                self.start_turn()
        self.broadcast()


def aid_ok(m):
    return isinstance(m.get("id"), str) and 0 < len(m["id"]) <= 64


class Conn:
    def __init__(self, sock):
        self.sock, self.wlock, self.alive = sock, threading.Lock(), True
        self.status, self.name, self.token = "new", "Guest", ""
        self.chan, self.helloed = None, False     # sealed channel (version 3), one per connection

    def _frame(self, text):
        data = text.encode("utf-8")
        n = len(data)
        return bytes([0x81]) + (bytes([n]) if n < 126 else bytes([126]) + struct.pack(">H", n) if n < 65536
                                else bytes([127]) + struct.pack(">Q", n)) + data

    def send(self, obj):
        try:
            with self.wlock:                                     # seal and send under one lock: frames must go out in order
                text = json.dumps(obj)
                self.sock.sendall(self._frame(self.chan.seal(text) if self.chan else text))
        except OSError:
            self.alive = False

    def send_raw(self, text):
        try:
            with self.wlock:
                self.sock.sendall(self._frame(text))
        except OSError:
            self.alive = False

    def close(self, code=None):
        self.alive = False
        try:
            if code:
                with self.wlock:
                    self.sock.sendall(bytes([0x88, 2]) + struct.pack(">H", code))
            self.sock.shutdown(2)
        except OSError:
            pass


class Handler(socketserver.BaseRequestHandler):
    def read(self, n):
        out = b""
        while len(out) < n:
            chunk = self.request.recv(n - len(out))
            if not chunk:
                raise ConnectionError()
            out += chunk
        return out

    def reply(self, code, body, ctype="text/plain; charset=utf-8", cache="no-store", extra=""):
        if isinstance(body, str):
            body = body.encode("utf-8")
        self.request.sendall(("HTTP/1.1 %s\r\nContent-Type: %s\r\nContent-Length: %d\r\nCache-Control: %s\r\n%s"
                              "Connection: close\r\n\r\n" % (code, ctype, len(body), cache, extra)).encode() + body)

    def handle(self):
        g = self.server.game
        try:
            head = b""
            while b"\r\n\r\n" not in head and len(head) < 16384:
                chunk = self.request.recv(4096)
                if not chunk:
                    return
                head += chunk
            lines = head.split(b"\r\n\r\n")[0].decode("latin-1").split("\r\n")
            parts = lines[0].split(" ")
            if len(parts) < 2 or parts[0] != "GET":
                return self.reply("405 Method Not Allowed", "GET only")
            url = urllib.parse.urlsplit(parts[1])
            q = dict(urllib.parse.parse_qsl(url.query, keep_blank_values=True))
            hdr = {k.strip().lower(): v.strip() for k, v in (l.split(":", 1) for l in lines[1:] if ":" in l)}
            if g.refuse == "deaf" and url.path in ("/", "/ws"):
                return
            if url.path.startswith("/g/%s/icon/" % ROOM):         # the room page asks for its pictures under the room
                url = url._replace(path=url.path[len("/g/%s" % ROOM):])
            if url.path == "/" or url.path == "/g/%s/" % ROOM:
                with open(self.server.page, "rb") as f:
                    return self.reply("200 OK", f.read(), "text/html; charset=utf-8", extra="Content-Security-Policy: %s\r\n" % CSP)
            if url.path.startswith("/icon/"):      # no access code needed, cacheable
                with g.lock:
                    g.log["icons"].append(url.path)
                if re.match(r"^/icon/brand/[a-z]+\.png$", url.path):      # the real logos
                    for ext, kind in ((".webp", "image/webp"), (".png", "image/png")):
                        f = os.path.join(os.path.dirname(self.server.page), "assets", "brand-" + url.path[12:-4] + ext)
                        if os.path.exists(f):
                            with open(f, "rb") as fh:
                                return self.reply("200 OK", fh.read(), kind, "public, max-age=3600")
                if re.match(r"^/icon/dice/[a-z]+\.png$", url.path) and g.dice_art:   # the real face pictures (WebP, as the plugin serves them)
                    f = os.path.join(os.path.dirname(self.server.page), "assets", "dice-" + url.path[11:-4] + ".webp")
                    if os.path.exists(f):
                        with open(f, "rb") as fh:
                            return self.reply("200 OK", fh.read(), "image/webp", "no-store")
                spec = ICON_FILES.get(url.path) if ICON_PATH.match(url.path) else None
                if not spec:
                    return self.reply("404 Not Found", "no such icon")
                return self.reply("200 OK", make_png(*spec), "image/png", "public, max-age=3600")
            if url.path == "/ctl":
                return self.reply("200 OK", json.dumps(g.ctl(q)), "application/json")
            if url.path == "/ctl/log":
                with g.lock:
                    return self.reply("200 OK", json.dumps(dict(g.log, conns=len(g.conns), share=g.sh.log, watching=len(g.sh.watches))), "application/json")
            if url.path == "/share":                             # the host's screen share page
                with open(os.path.join(os.path.dirname(self.server.page), "share.html"), "rb") as f:
                    return self.reply("200 OK", f.read(), "text/html; charset=utf-8", extra="Content-Security-Policy: %s\r\n" % SHARE_CSP)
            if url.path == "/g/%s/here" % ROOM:                  # the relay's "is this game still on, with this link?"
                return self.reply("204 No Content" if g.wire == "v3" and q.get("kid") == sealed.key_id(g.key) else "410 Gone", "")
            if url.path not in ("/ws", "/g/%s/ws" % ROOM):
                return self.reply("404 Not Found", "not found")
            if g.refuse == "full" and "code" not in q:           # relay: the room has no free place (the link itself is good)
                with g.lock:
                    g.log["refused"].append("full")
                return self.reply("503 Service Unavailable", "full")
            if "code" in q and "sec-websocket-key" in hdr:             # the room page's run, or the home page's ('home')
                accept = base64.b64encode(hashlib.sha1((hdr["sec-websocket-key"] + WS_GUID).encode()).digest()).decode()
                self.request.sendall(("HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n"
                                      "Sec-WebSocket-Accept: %s\r\n\r\n" % accept).encode())
                if g.refuse == "4503":                           # relay (2026-12-11): too many typed-code guests, or the room is full
                    with g.lock:
                        g.log["refused"].append("4503 code")
                    return Conn(self.request).close(4503)
                return self.code_run(g, q["code"], "home" if url.path == "/ws" else ROOM)
            share = g.wire == "v3" and url.path == "/ws" and q.get("kid") == sealed.key_id(g.sh.share_key)
            known = share or (q.get("kid") == sealed.key_id(g.key) if g.wire == "v3" else q.get("t") == g.legacy_token)
            if not known or g.refuse == "403" or "sec-websocket-key" not in hdr:
                with g.lock:
                    g.log["refused"].append("403")
                return self.reply("403 Forbidden", "wrong or missing access code")
            accept = base64.b64encode(hashlib.sha1((hdr["sec-websocket-key"] + WS_GUID).encode()).digest()).decode()
            self.request.sendall(("HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n"
                                  "Sec-WebSocket-Accept: %s\r\n\r\n" % accept).encode())
            if g.refuse in ("1008", "4503"):                     # 4503: the relay's "full" or "busy" on an opened line (a good link)
                with g.lock:
                    g.log["refused"].append(g.refuse)
                return Conn(self.request).close(int(g.refuse))
            self.ws(g, share)
        except (ConnectionError, OSError):
            pass

    def frames(self):
        """Text frames from the browser, one at a time; None when it closed."""
        while True:
            b0, b1 = self.read(2)
            n = b1 & 0x7F
            if n == 126:
                n = struct.unpack(">H", self.read(2))[0]
            elif n == 127:
                n = struct.unpack(">Q", self.read(8))[0]
            mask = self.read(4) if b1 & 0x80 else b"\0\0\0\0"
            data = bytes(b ^ mask[i & 3] for i, b in enumerate(self.read(n)))
            if b0 & 0x0F == 8:
                return None
            if b0 & 0x0F == 1:
                return data.decode("utf-8", "replace")

    def code_run(self, g, first, room=ROOM):
        """The game's end of a typed-code join (TypedCodeDesk): hello, Ya -> Yb + sealed link key, confirmation."""
        c = Conn(self.request)
        with g.lock:
            code, link = g.code, sealed.key_text(g.key)
            g.log.setdefault("codes", []).append({"first": first, "live": bool(code), "room": room})
        if not code or code[:4] != first:
            return c.close(4404)
        if g.code_wrong >= 5:
            return c.close(4429)
        run = typed_code.HostRun(code, room)
        c.send_raw(run.hello())
        try:
            ya = self.frames()
            if ya is None:
                return c.close()
            with g.lock:
                g.code_wrong += 1                                # counted when Ya arrives, given back on a good confirmation
            answer = run.answer(ya, link)
            if answer is None:
                return c.close(4401)
            c.send_raw(answer)
            ok = run.confirm(self.frames() or "")
            with g.lock:
                if ok:
                    g.code_wrong -= 1
                g.log["codes"][-1]["ok"] = ok
                dead = g.code_wrong >= 5
            c.close(1000 if ok else 4429 if dead else 4401)
        except (ConnectionError, OSError):
            pass

    def ws(self, g, share=False):
        c = Conn(self.request)
        with g.lock:
            g.conns.append(c)
            if share:
                g.sh.opened(c)
            elif g.wire == "v3":                                   # the server speaks first, sealed
                c.chan = sealed.Channel(g.key, False)
                g.log["his"].append(id(c) % 1000000)
                c.send({"type": "hi", "protocol": 3, "sid": BAD_ID if g.bad_sid else c.chan.local_id()})
                if g.hello_deadline > 0:
                    threading.Timer(g.hello_deadline, lambda: (c.alive and not c.helloed) and c.close(1008)).start()
        try:
            buf = b""
            while c.alive:
                b0, b1 = self.read(2)
                n = b1 & 0x7F
                if n == 126:
                    n = struct.unpack(">H", self.read(2))[0]
                elif n == 127:
                    n = struct.unpack(">Q", self.read(8))[0]
                mask = self.read(4) if b1 & 0x80 else b"\0\0\0\0"
                data = bytes(b ^ mask[i & 3] for i, b in enumerate(self.read(n)))
                op = b0 & 0x0F
                if op == 8:
                    break
                if op == 9:
                    with c.wlock:
                        self.request.sendall(bytes([0x8A, len(data)]) + data)
                    continue
                if op not in (0, 1):
                    continue
                buf += data
                if not b0 & 0x80:
                    continue
                text, buf = buf, b""
                try:
                    text = text.decode("utf-8")
                    if c.chan:
                        text, err = c.chan.open(text)
                        if err:                                  # any frame that does not open closes the connection
                            with g.lock:
                                g.log["sealed_errors"].append(err)
                            c.close(1008)
                            break
                    m = json.loads(text)
                except ValueError:
                    continue
                if isinstance(m, dict):
                    self.message(g, c, m)
        finally:
            c.alive = False
            with g.lock:
                if c in g.conns:
                    g.conns.remove(c)
                g.sh.closed(g, c)

    def message(self, g, c, m):
        kind = m.get("type")
        if getattr(c, "share", False):
            with g.lock:
                g.sh.from_share(g, c, m)
            return
        if kind in ("watch", "rtc", "qr"):
            with g.lock:
                g.sh.from_guest(g, c, m)
            return
        if kind == "ping":
            return c.send({"type": "pong", "n": m.get("n")})
        if kind == "act":
            with g.lock:
                res, delay = g.on_act(c, m)
            if res is None:
                return
            if delay:
                time.sleep(delay)
            with g.lock:
                c.send(res)
                if res["code"] == "ok" and not res["duplicate"]:
                    g.broadcast()
            return
        if kind in ("vote", "ready", "decline", "propose"):
            with g.lock:
                res, delay = g.on_decision_msg(c, m)
            if res is None:
                return
            if delay:
                time.sleep(delay)
            with g.lock:
                c.send(res)
                g.broadcast()
            return
        if kind == "roll":
            with g.lock:
                g.log["other"].append(m)                         # the page checks see who pressed Roll
                if g.decision and g.decision["state"] == "roll" and m.get("decision") == g.decision["id"]:
                    g.go(2)                                  # every page here is seat 2
                    g.broadcast()
            return
        if kind == "look" and isinstance(m.get("actor"), int) and m.get("actor"):
            with g.lock:                                         # the game's own inspect view: what CombatLook.Unit sends
                u = g.unit(m["actor"])
                if u:
                    c.send(g.unit_out(u))
            return
        if kind == "look" and isinstance(m.get("moves"), int):       # what CombatLook.Moves sends for the icon key
            with g.lock:
                g.log["other"].append(m)
                now = m["moves"] == g.turn.get("actor")
                c.send({"type": "moves", "hero": m["moves"], "turn": now, "effects": [
                    {"name": "Blind", "tone": "bad", "desc": "50% chance to miss the next attack.", "by": [{"skill": "Flashbang", "on": "the target"}, {"skill": "Smoke", "on": "the enemies"}]},
                    {"name": "Bleed", "tone": "dot", "desc": "", "by": [{"skill": "Wicked Slice", "on": "the target"}]},
                    {"name": "Block", "tone": "good", "desc": "Receive 50% less damage from the next attack.", "by": [{"skill": "Take Aim", "on": "themselves"}]}]})
            return
        if kind == "drop":
            with g.lock:
                g.on_drop(c, m)
            return
        if kind == "sell":
            with g.lock:
                g.on_sell(c, m)
            return
        if kind in ("signal", "dibs", "wish"):
            with g.lock:
                g.on_extra(c, m)
            return
        if kind == "manage":
            with g.lock:
                res, delay = g.on_manage(c, m)
            if res is None:
                return
            if delay:
                time.sleep(delay)
            with g.lock:
                c.send(res)
                if res["code"] == "ok" and not res["duplicate"]:
                    g.broadcast()
            return
        with g.lock:
            if kind == "hello":
                g.on_hello(c, m)
            elif kind in ("playFor", "remove"):
                g.on_host_seat(c, m)
            elif kind == "hero":
                g.on_hero(c, m)
            elif kind == "rename":
                c.name = str(m.get("name") or c.name)[:24]
                g.log["renames"].append(c.name)
                if c.token in g.devices:
                    g.devices[c.token] = c.name
                g.broadcast()
            else:
                g.log["other"].append(m)


class Server(socketserver.ThreadingTCPServer):
    allow_reuse_address = True
    daemon_threads = True


def main():
    p = argparse.ArgumentParser(description="Mock host for the controller page.")
    p.add_argument("--port", type=int, default=26970)
    p.add_argument("--bind", default="127.0.0.1", help="0.0.0.0 to allow a phone on the same network")
    p.add_argument("--wire", choices=("v3", "legacy"), default="v3", help="v3 = sealed channel, link with #k=; legacy = plain, link with ?t=")
    p.add_argument("--key", default="", help="v3 link key (43 base64url characters); random if omitted")
    p.add_argument("--hello-deadline", type=float, default=5.0, help="close a v3 connection with no valid hello this many seconds after hi; 0 = never")
    p.add_argument("--token", default="", help="legacy access code (hex); random if omitted")
    p.add_argument("--page", default=PAGE)
    p.add_argument("--approve-ms", type=int, default=2000, help="auto-approve a new device after this long; -1 = never (use /ctl?approve=1)")
    p.add_argument("--approve-now", action="store_true")
    p.add_argument("--reject", action="store_true", help="answer new devices with 'rejected'")
    p.add_argument("--start", choices=("fight", "lobby"), default="fight")
    p.add_argument("--speed", type=float, default=1.0, help="2 = partner/enemy/animation waits are twice as short")
    p.add_argument("--hold", action="store_true", help="nothing advances by itself; use /ctl?step=1 or /ctl?goto=...")
    p.add_argument("--mode", choices=MODES, default="ok", help="how every 'act' is answered; silent = never, silent-once = only the resend")
    p.add_argument("--delay-ms", type=int, default=0, help="wait before answering an 'act'")
    p.add_argument("--manage-mode", choices=MODES, default="ok", help="how every 'manage' is answered (failed = 'the bag is full')")
    p.add_argument("--manage-delay-ms", type=int, default=0, help="wait before answering a 'manage'")
    p.add_argument("--manage", choices=("auto", "open", "closed"), default="auto", help="auto = closed during a fight, open in the lobby")
    p.add_argument("--legacy", action="store_true", help="behave like a version 1 server: no sheets, bag or manage")
    p.add_argument("--place", choices=sorted(PLACES), default=None, help="show a place card with its buttons (try --start lobby --place inn)")
    p.add_argument("--partner", choices=("none", "agree", "disagree", "decline"), default="none",
                   help="what the pretend host does in group decisions, 1.5 s after you (disagree = the dice come out)")
    p.add_argument("--decide", default="", help="open this decision 3 s after start: fork, node, region, confession, rest, embark, retreat, done")
    p.add_argument("--takeover", action="store_true", help="the page is the host and may act for seat 1's heroes")
    p.add_argument("--drop-after", type=float, default=0, help="cut every connection once after this many seconds")
    p.add_argument("--bye-after", type=float, default=0, help="send 'bye' and close after this many seconds")
    a = p.parse_args()
    count, failures = sealed.self_check()
    if failures:
        print("sealed.py does not match tools/crypto-vectors/vectors.json: " + ", ".join(failures[:5]))
        return 1
    if a.key and not sealed.key_from_text(a.key):
        print("--key must be 43 base64url characters (32 bytes)")
        return 2
    game = Game(a)
    srv = Server((a.bind, a.port), Handler)
    srv.game, srv.page = game, a.page
    if a.decide:
        threading.Timer(3.0, lambda: game.ctl({"decide": a.decide})).start()
    if a.drop_after:
        threading.Timer(a.drop_after, lambda: game.ctl({"drop": "1"})).start()
    if a.bye_after:
        threading.Timer(a.bye_after, lambda: game.ctl({"bye": "The host closed this controller."})).start()

    def ticker():
        while True:
            time.sleep(0.05)
            game.tick()
    threading.Thread(target=ticker, daemon=True).start()
    where = "http://%s:%d/" % ("127.0.0.1" if a.bind == "0.0.0.0" else a.bind, srv.server_address[1])
    link = where + ("#k=" + sealed.key_text(game.key) if a.wire == "v3" else "?t=" + game.legacy_token)
    print("controller mock (%s; crypto self-check: %s): %s" % (a.wire,
          "%d ok" % count if failures is not None else "vectors file not found, skipped", link), flush=True)
    try:
        srv.serve_forever()
    except KeyboardInterrupt:
        pass
    return 0


if __name__ == "__main__":
    sys.exit(main())
