#!/usr/bin/env python3
"""Play Keepverse in text, on the saves the client uses. Start Keepverse.Server first.

    scripts/play.py new Ada korrin hook-axe might=5 vigor=5 bulwark=5 , board , take even , look
    scripts/play.py go 0,1 , use shoulder-charge A , end

Commands are separated by a lone comma; the first refusal stops the line. Names may be cut short.
Every command and what came of it is added to the log (see --log), one JSON object a line.

  saves | open ID                                           go on with a save
  new NAME SPECIES WEAPON|none [STACK] SCORE=N...           begin; STACK is who marches along; `new` alone tells what there is
  camp | board | hero | tree | legion                       read a page; "board" tells too which contract brings most at the
                                                            next peddler, and how full it would make the backs
  places N N...                                             order of your stacks; the first are led first. N from "legion"
  split N BODIES | join N INTO | send N BODIES new|home|L   bodies into a stack of their own, one stack into another, to a legion
  accept BODIES                                             take in those who laid down their arms; "try" before any of these looks first
  burden | goods                                            who carries what and what it costs them; every good, and whose back suits it
  move N|all GOOD FROM TO | move bag N FROM TO              by hand; FROM and TO are H, a number from "burden", or ground
  pack                                                      forgets what was moved by hand and packs from the start
  try take KIND | try night | try stay                      what the days there and back, the night, or three days in camp would take of
                                                            food, water and strength
  market                                                    who comes to barter, what they want, what they have and would take for it
  barter N GOOD... bag N... for N... N KIND... [even]       goods and spare gear for pieces of the cart, food and people; "even" adds
                                                            or takes back the least that makes it level; "try" looks first here too
  altar | people                                            what the souls of the fallen call; everyone with a name
  call RITE [10] | muster KIND N | promote N                people; bodies; somebody out of stack N. "try muster" looks first
  march WHO | rest WHO | lead N WHO                         beside the hero or in camp; stack N follows WHO, "hero" too
  wounds | tend WHO | stay [N] | farewell                   who is hurt and how long; a wound one step better for souls; rest in camp; part from the dead
  pacts | bind WHO | release WHO | honour WHO | room        who serves you and how gladly; a ritual for them; a place for one more
  patron [WHO] | renown | captures                           who stands behind you from camp; what each has done; who could be taken alive
  fusion | star WHO A B... | rise WHO                       the book and the stars; a star out of others; one rung higher, once
  try fuse A B [TRAIT...] | fuse A B [TRAIT...]             what two would become, and make it; named traits are kept for sure
  outfit [N] | give N THING | fill N | strip N PLACE        what stack N has and could have: a path, arms, coats, kit; for all of them
  companies | christen N NAME                               what each stack has lived through; a name for it
  standard | fly PATTERN WHO [NAME] | bear WHO | sew RIBBON  what flies over the legion, who carries it, and what is told on it
  rename WHO NAME | lock WHO                                a name of your own; held fast
  of WHO COMMAND...                                         hero, tree, wear, remove, raise, reset, node, forget for anybody
  take safe|even|bold                                       take a contract; "try" first says how long it takes
  sets | feed NAME                                          what belongs together when it is worn, and what makes it grow
  creatures | make NAME | chronicle                         the book of wild creatures; what their parts make; what has happened
  road | try road NAME | road NAME                          where the camp is and what each road would leave you with; the same for
                                                            everybody in the line; set out. NAME is a road or the place at its end
  on | go | rest | back                                     on the road: one more day; until something happens; stay a day; turn round
  slip | fight                                              past whoever stands in the way, when everybody is Light; or through them
  lands | out | map | home                                  the lands there are; out to the one around the camp; what is known of it; come back in, at the camp
  walk C,R | try walk C,R | creep | rise | halt | night     the legion on the land; C,R is column and row; night ends the day
  on                                                        goes on with a way of several days until they are there or something happens
  burn|freeze|smash|clear|dig C,R | try burn C,R ...            change a hex beside the legion; `deeds` lists them, and who can
                                                            creeping sees further and costs double a step, and whoever is attacked from there is found resting
  attack NAME | use NAME [smash|clear|...]                  wild creatures or a thing beside the legion, by the letter on the map
  welcome NAME [BODIES] | try welcome NAME [BODIES]         takes in wild creatures who are willing today, for souls
  quests | promise N | deliver N                            what people in the camp ask for, by its number there
  look | plans                                              the field; what the enemy means to do
  what WORD                                                 explains a word of the field: a ground, a status, a skill, pincer
  tries                                                     what every ready skill would do to every target
  try go Q,R | try use SKILL WHERE                          what one command would lead to
  go Q,R | back | use SKILL WHERE | hold | end              fight; WHERE is Q,R or a letter from the field,
                                                            or nothing for whoever acts;
                                                            back takes a move back that came to nothing
  auto | auto all                                           whoever acts decides for themselves, this turn or to the end
  down | down all | down H 1...                             puts a pack down: for a turn; or, before the first order, exactly these
  flee | leave | leave now                                  one of yours goes over the rim, alive; walk off when it is over, or before
  pick N [wear] | wear N | remove SLOT                      the spoils and the bag, counted from 1
  carry SKILL SKILL...                                      the learned skills that come along into a fight
  raise SCORE [N] | reset | node NODE | forget              points, N at once, and nodes
  spend kind|even|force|finesse|bastion                     every point that is left at once: as their kind does, or one way
  builds | keep NAME | put NAME | drop NAME                 a whole way of being somebody, by name: points, nodes, skills, gear
  school WHO | school none                                  everybody hands on to WHO what they learn; or each learns for themselves
"""
import argparse, json, os, re, sys, tempfile, urllib.request

HOME = os.path.join(tempfile.gettempdir(), "keepverse-play")
GROUND = {"open": " ", "water": "~", "ember": "^", "ice": "=", "stone": "#", "brush": '"'}


class Refused(Exception):
    pass


class Player:
    who = None  # whom a command about gear, points and nodes is for, when it is not the hero

    def __init__(self, url, name):
        self.url, self.file = url, f"{HOME}-{name}.json"
        self.save = json.load(open(self.file))["save"] if os.path.exists(self.file) else None

    def call(self, verb, **ask):
        body = json.dumps({"save": self.save, "give": None} | ask).encode()
        request = urllib.request.Request(f"{self.url}/api/play/{verb}", body, {"content-type": "application/json"})
        answer = json.load(urllib.request.urlopen(request))
        if answer["refusal"]:
            raise Refused(answer["refusal"])
        if answer["save"] != self.save:
            self.save = answer["save"]
            json.dump({"save": self.save}, open(self.file, "w"))
        return answer["value"]

    def read(self, page):
        return self.call("read", page=f"{page}/{self.who}" if self.who and page in ("hero", "tree") else page)

    def send(self, command, **give):
        if self.who and command.split(".")[0] in ("gear", "attribute", "tree"): give["who"] = self.who
        return self.call("send", command=command, give=give or None)

    def preview(self, command, **give):
        if self.who and command.split(".")[0] in ("gear", "attribute", "tree"): give["who"] = self.who
        return self.call("preview", command=command, give=give or None)


def find(items, text, *keys):
    """The one item whose id or name begins with the text."""
    def words(i):
        return [str(i[k]).lower().split(".")[-1].replace(" ", "-") for k in keys]
    text = text.lower().replace(" ", "-")
    hits = [i for i in items if text in words(i)] or [i for i in items if any(w.startswith(text) for w in words(i))]
    if len(hits) != 1:
        raise Refused(f"'{text}' fits {len(hits)} of: {', '.join(words(i)[0] for i in items)}")
    return hits[0]


def at(h):
    return f"{h['q']},{h['r']}"


def tags(view):
    """H is the hero, T the troops, letters are enemies."""
    return {a["id"]: letter(a["id"]) for a in view["actors"]}


def letter(id):
    """Of an actor, and the same one all fight long, whoever has gone: H the hero, W to Z who leads beside them, a number for each
    of their stacks, and the other letters for enemies."""
    kind, _, n = id.partition("-")
    n = int(n) if n.isdigit() else 1
    if kind in ("hero", "troops", "commander"): return "H" if kind == "hero" else str(n) if kind == "troops" else "WXYZ"[n - 1]
    return "ABCDEFGIJKLMNOPQRS"[n - 1] if n < 19 else id


def place(view, text):
    if "," in text:
        try: q, r = map(int, text.split(","))
        except ValueError: raise Refused(f"'{text}' is no place: write Q,R as in 1,-2")
        return {"q": q, "r": r}
    for actor in view["actors"]:
        if tags(view)[actor["id"]] == text.upper():
            return actor["at"]
    raise Refused(f"nobody here is '{text}'")


def word(view, id):
    known = view["words"].get(id)
    return known["name"] if known else id.split(".")[-1]


def statuses(view, list):
    return " ".join(f"{word(view, s['id'])}{'x%d' % s['stacks'] if s['stacks'] > 1 else ''}" for s in list)


def field(view):
    name, tile = tags(view), {(t["at"]["q"], t["at"]["r"]): t["ground"].split(".")[-1] for t in view["tiles"]}
    here = {(a["at"]["q"], a["at"]["r"]): name[a["id"]] for a in view["actors"] if a["hp"]["now"] > 0}
    marked = {(h["q"], h["r"]) for m in view["marks"] for h in m["hexes"]}
    packs = {(x["at"]["q"], x["at"]["r"]) for x in view["piles"]}
    size = view["radius"]
    print(f"{view['title']}, round {view['round']} of {view['lastRound']}{' (who still stands then has beaten you)' if view['lastRound'] - view['round'] < 3 else ''}. {view['opening']['name']}: {view['opening']['text']}")
    for twist in view["twists"]:
        print(f"{twist['name']}: {twist['text']}")
    for r in range(-size, size + 1):
        row = [(q, r) for q in range(-size, size + 1) if (q, r) in tile]
        print(" " * (4 * abs(r)) + "".join(f"{f'{q},{r}':>5}{here.get((q, r), GROUND.get(tile[q, r], '?'))}{'!' if (q, r) in marked else ' '}{'%' if (q, r) in packs else ' '}" for q, r in row))
    print("ground: " + ", ".join(f"{GROUND.get(g, '?')} {word(view, 'ground.' + g)}" for g in sorted(set(tile.values())) if g != "open") + ("; ! marked" if marked else "") + ("; % a pack" if packs else ""))
    piles(view)
    for m in view["marks"]:
        print(f"! {name.get(m['actor'], '?')}: {word(view, m['skill'])} {'runs down' if m['from'] else 'lands on'} {' '.join(at(h) for h in m['hexes'])} when it acts again{', as they stand: ' + ', '.join('%s %d%s' % (letter(h['actor']), h['amount'], ' FALLS' if h['falls'] else '') for h in m['harms']) if m['harms'] else ', nobody stands there'}")
    for a in view["actors"]:
        if a["hp"]["now"] > 0:
            facts = ", ".join(f"{f['name']} {f['value']}" for f in a["facts"] if not good(f)) + bears(a["facts"])
            print(f"{name[a['id']]} {a['name']}{' (captain)' if a['rank'] == 'elite' else ''} at {at(a['at'])}: {a['hp']['now']}/{a['hp']['max']}"
                  f"{' +%d ward' % a['ward'] if a['ward'] else ''}, {a['bodies']['now']} bodies {statuses(view, a['statuses'])}{spent(a)}| {facts}")
    print("order: " + " ".join(name[t["actor"]] for t in view["order"] if t["round"] == "now" and t["state"] != "done")
          + " | next: " + " ".join(name[t["actor"]] for t in view["order"] if t["round"] == "next"))
    plans(view)
    if view["result"]:
        print(f"*** {view['result']} ***  (leave)")
    elif choices := view["choices"]:
        print(f"you are {name[choices['actor']]}. go: {' '.join(at(h) for h in choices['move']) or 'nowhere'}{'; or back' if choices['canTakeBack'] else ''}{'; or down, for the whole turn' if choices['canPutDown'] else ''}")
        for s in choices["skills"]:
            if s["open"]:
                print(f"  {s['id'].split('.')[-1]} ({', '.join([s['slot']] + [price(c) for c in s['costs']])}): " + (f"at {' '.join(at(h) for h in s['targets']) or 'nothing in reach'}" if s["ready"] else s["blocked"]))


def spent(actor):
    return "".join("%s %d/%d " % (p["name"], p["left"], p["most"]) for p in actor["pools"] if p["left"] < p["most"])


def price(cost):
    return ("gives back " if cost["amount"] < 0 else "") + "%d %s" % (abs(cost["amount"]), cost["name"])


def piles(view):
    for x in view["piles"]:
        where = f"% at {at(x['at'])}: the pack of {letter(x['owner'])}" if not x["by"] else f"% {letter(x['by'])} at {at(x['at'])} has the pack of {letter(x['owner'])} on its back, {over(x['off'])}"
        print(where + ": " + (", ".join(f"{f['value']} {f['name']}" for f in x["holds"]) or "nothing of use"))


def over(turn):
    """When a thief is over the rim, counted in its own turns from the next one."""
    return "and finds no way out" if not turn else f"over the rim in its {'next' if turn == 1 else '%d%s' % (turn, {2: 'nd', 3: 'rd'}.get(turn, 'th'))} turn"


def good(fact):
    return (fact["kind"] or "").startswith("good.") or fact["kind"] == "gear"


def bears(facts):
    return " carrying " + ", ".join(f"{f['value']} {f['name']}" for f in facts if good(f)) if any(map(good, facts)) else ""


def plans(view):
    for i in view["intents"]:
        print(f"plan {plan(view, i)}")


def plan(view, i):
    name = tags(view)
    does = (f"{word(view, i['skill'])} {name.get(i['target'], '?')} for {i['amount']}" if i["skill"] and i["target"]
            else f"prepare {word(view, i['skill'])} at someone" if i["skill"] and not i["path"] else "LEAVE over the rim" if i["leaves"] else "wait" if not i["path"] else walks(view, i))
    q = i["quick"]
    also = f"{word(view, q['skill'])}{' ' + name.get(q['target'], '?') if q['target'] else ' ' + at(q['hexes'][-1]) if q['hexes'] else ''}" if q else ""
    parts = [also if q and q["first"] else "", ("run to " if any(m["actor"] == i["actor"] and m["from"] for m in view["marks"]) else "walk to ") + at(i["path"][-1]) if i["path"] else "", does, also if q and not q["first"] else ""]
    # Said once when it is only what the blow itself says.
    told = [(i["target"], i["amount"])] if i["skill"] else []
    hurt = ", ".join(f"{letter(h['actor'])} {h['amount']}{' FALLS' if h['falls'] else ''}" for h in i["harms"] if h["falls"] or (h["actor"], h["amount"]) not in told)
    owners = [letter(x["owner"]) for x in i["takes"]] or [letter(x["owner"]) for x in view["piles"] if x["by"] == i["actor"]]
    gone = f"gone with it {'this turn' if i['off'] == 1 else 'in %d turns, this one counted' % i['off']}" if i["off"] else "no way out"
    packs = f"; {'TAKES' if i['takes'] else 'makes for the rim with'} the pack of {', '.join(owners)}, {gone}" if owners else ""
    return f"{letter(i['actor'])}: {', '.join(p for p in parts if p)}{packs}{'; in all it hurts ' + hurt if hurt else ''}{'' if i['sure'] else ' (may change)'}"


def walks(view, intent):
    """Where a walk leads, seen from whoever plays."""
    me = next((a["at"] for a in view["actors"] if a["id"] == (view["choices"] or {"actor": "hero"})["actor"]), None)
    start = next(a["at"] for a in view["actors"] if a["id"] == intent["actor"])
    if not me: return "no blow"
    was, now = apart(start, me), apart(intent["path"][-1], me)
    return f"{'come closer' if now < was else 'back away' if now > was else 'circle'} ({now} from you)"


def apart(a, b):
    q, r = a["q"] - b["q"], a["r"] - b["r"]
    return max(abs(q), abs(r), abs(q + r))


def told(view, events):
    """One line for each turn."""
    line = []
    def who(id): return letter(id) if id else "nobody"
    for e in events:
        kind = e["type"]
        if kind in ("RoundStart", "RoundEnd", "Turn"):
            if len(line) > 1 or line and not line[0].startswith("as round"): print("  " + "; ".join(line))
            line = [f"round {e['round']}" if kind == "RoundStart" else f"as round {e['round']} ends:" if kind == "RoundEnd" else f"{who(e['actor'])}:"]
        elif kind == "Moved": line.append(f"{who(e['actor'])} {e['how']} to {at(e['path'][-1])}")
        elif kind == "Acted": line.append(word(view, e["skill"]) + (f" on {who(e['target'])}" if e.get("target") else ""))
        elif kind == "Prepared": line.append(f"{who(e['actor'])} prepares {word(view, e['skill'])} on {' '.join(at(h) for h in e['area'])}")
        elif kind == "Left": line.append(f"{who(e['actor'])} LEAVES with {e['bodies']} alive")
        elif kind == "Hit" and not e["amount"]: line.append(f"{who(e['by'])} misses {who(e['actor'])} ({', '.join(word(view, b) for b in e['boosts'])})")
        elif kind == "Pool": line.append(f"{who(e['actor'])} has {e['left']}/{e['most']} {e['pool']} left")
        elif kind == "Hit": line.append(f"{who(e['by'])} hits {who(e['actor'])} {e['amount']}{' as a parting blow' if e['source'] == 'parting-blow' else ''}{' (' + ', '.join(word(view, b) for b in e['boosts']) + ')' if e['boosts'] else ''}")
        elif kind == "Impact": line.append(f"impact {who(e['actor'])} {e['amount']}")
        elif kind == "Tick": line.append(f"{word(view, e['status'])} {who(e['actor'])} {e['amount']}")
        elif kind == "Healed": line.append(f"{who(e['actor'])} healed {e['amount']}")
        elif kind == "Status": line.append(f"{who(e['actor'])} {'no longer ' if e['gone'] else ''}{word(view, e['status']['id'])}")
        elif kind == "Triggered": line.append(f"[{e['name']}]")
        elif kind == "ActorFell": line.append(f"{who(e['actor'])} FALLS")
        elif kind == "PutDown": line.append(f"{who(e['actor'])} puts its pack down at {at(e['at'])}")
        elif kind == "LeftBehind": line.append(f"its pack lies at {at(e['at'])}")
        elif kind == "TakenUp": line.append(f"{who(e['actor'])} TAKES the pack of {who(e['owner'])}")
        elif kind == "Dropped": line.append(f"the pack of {who(e['owner'])} lies at {at(e['at'])} again")
        elif kind == "CarriedOff": line.append(f"{who(e['actor'])} CARRIES OFF the pack of {who(e['owner'])}")
        elif kind == "Ended": line.append(e["result"].upper())
    if line: print("  " + "; ".join(line))


def outcome(view, preview):
    name, parts = tags(view), []
    for o in preview["outcomes"]:
        hp = o["hp"]
        part = name.get(o["actor"], o["actor"]) + (f" {hp['before']}->{hp['after']}" if hp["before"] != hp["after"] else "")
        part += " FALLS" if o["falls"] else ""
        part += f" to {at(o['to'])}" if o["to"] else ""
        part += f" {statuses(view, o['statuses'])}" if o["statuses"] else ""
        parts.append(part + (f" [{', '.join(o['notes'])}]" if o["notes"] else ""))
    return ("; ".join(parts) or "nothing") + ("" if preview["sure"] else " -- on the whole: some of it hangs on chance")


def changes(list):
    return "; ".join(f"{c['name']} {c['before']}->{c['after']}" for c in list) or "changes nothing"


def item(i):
    return f"{i['name']} ({i['slot']}, {i['rarity']}{', once worn by ' + i['once'] if i['once'] else ''}): " + "; ".join(g["text"] + (" NOT YET" if any(not n["met"] for n in g["needs"]) else "") for g in i["gifts"])


def brief(h):
    return f"{h['name']}, {h['species'].split('.')[-1]}, level {h['level']}, {h['xp']}/{h['xpToNext']} experience, {h['points']} points, {h['nodes']} nodes to open"


def order(view, words):
    """A battle command from words."""
    if not view["choices"]: raise Refused("nobody of yours can act now")
    if words[0] == "flee": return {"do": "leave"}
    if words[0] == "down": return {"do": "down"}
    if words[0] == "go": return {"do": "move", "to": place(view, words[1])}
    if words[0] == "use":
        open_ = [s for s in view["choices"]["skills"] if s["open"]]
        return {"do": "skill", "skill": find(open_, words[1], "id", "name")["id"], "at": place(view, words[2] if len(words) > 2 else tags(view)[view["choices"]["actor"]])}
    return {"do": words[0]}


def spot(h):
    """Column and row of a hex of the land."""
    return f"{h['q'] + h['r'] // 2},{h['r']}"


def hexed(text):
    try: c, r = map(int, text.split(","))
    except ValueError: raise Refused(f"'{text}' is no place: write column,row as in 12,7")
    return {"q": c - r // 2, "r": r}


# Friendly is not yet willing: who would come along says so.
TEMPER = {"eager": "friendly", "open": "calm", "wary": "wary", "hostile": "hostile"}


def lettered(v):
    """Capitals are wild creatures, small letters things, and each keeps its letter."""
    all, late = {}, []
    for p in v["pieces"]:
        at = re.fullmatch(r"(?:wild|thing)-(\d+)(?:\..*)?", p["id"])
        if at: all[("ABCDEFGHIJKLMN" if p["kind"] == "wild" else "abcdefghijklmn")[int(at[1]) - 1]] = p
        else: late.append(p)
    # What came after the land was made has the letters from the end.
    return {**all, **{"zyxwvutsrqpo"[n]: p for n, p in enumerate(sorted(late, key=lambda p: int(p["id"].split("-")[-1])))}}


def land(v):
    hot = {spot(h) for h in v["threatened"]} | {spot(o["at"]) for o in v["omens"]}
    on = {spot(p["at"]): k for k, p in lettered(v).items()} | {spot(v["camp"]): "^"} | {spot(l["at"]): "@" for l in v["legions"]}
    sky = v["sky"]
    print(f"{v['name']}, day {v['day']}, {sky['now']} for {sky['since']} day{'s' if sky['since'] > 1 else ''}{', changing in %d' % sky['changes'] if sky['changes'] else ''}. {v['text']}")
    for h in v["heard"]: print(f"  People tell: {h['name']}" + (f", a {h['who']} that found the {h['thing']}," if h["who"] else "") + f" at {h['place']}, {h['ago']} days ago")
    for o in v["omens"]: print(f"  FORETOLD: {o['name']} at {spot(o['at'])} in {o['in']} days, unless that hex is changed before. {o['text']}")
    if n := v["news"]: print(f"  The fight: {'won' if n['won'] else 'lost'}, {n['xp']} experience{', a new level' if n['levelled'] else ''}; parts: " + (", ".join(f"{g['have']} {g['name']}" for g in n["parts"]) or "none"))
    print("   " + "".join(f"{c % 10} " if c % 5 else f"{c:<2}" for c in range(v["wide"])))
    for r, row in enumerate(v["rows"]):
        cells = [on.get(f"{c},{r}") or ("!" if f"{c},{r}" in hot else None) or ("?" if sign == " " else sign) for c, sign in enumerate(row)]
        print(f"{r:>2} " + (" " if r % 2 else "") + "".join(x + ("'" if v["ages"][r * v["wide"] + c] > 0 else " ") for c, x in enumerate(cells)))
    print("@ you, ^ camp, ? nobody has been there, ' not seen today; " + ("! may burn tonight, or something foretold begins there; " if hot else "") + ", ".join(f"{k} {v['words'][g]['name']}" for k, g in v["legend"].items()))
    for n in v["names"]: print(f"  {n['name']} at {spot(n['at'])}{'' if n['seen'] else ', they say'}")
    for k, p in lettered(v).items():
        when = f"they say, {'today' if p['ago'] == 0 else '%d days ago' % p['ago']}" if p["hearsay"] else "in sight" if p["ago"] == 0 else f"seen {p['ago']} days ago"
        head = f"  {k} {p['name']} at {spot(p['at'])}, {when}: "
        if p["kind"] == "wild":
            print(head + f"{p['bodies']} bodies, level {p['level']}, {TEMPER[p['mood']]}" + {None: "", "pit": ", HELD in a pit today", "prey": ", EYES ONLY FOR EACH OTHER today: whoever walks up is not noticed"}[p["bound"]] + (f", they live around {spot(p['home'])}" if p["home"] else "") + (f"; they would COME ALONG today for {p['asks']} souls each: `try welcome {k}`" if p["asks"] else ""))
        else:
            print(head + f"{p['state']}. {p['text']}")
            for u in p["uses"]:
                gives = [f"{g['have']} {g['name']}{', for the ' + ' and the '.join(g['uses']) if g['uses'] else ''}" for g in u["gives"]] + ([f"see {u['sees']} hexes far"] if u["sees"] else [])
                print(f"     `use {k}{' ' + u['deed'].lower() if u['deed'] else ''}`" + (f": {', '.join(gives)}" if gives else "") + (f", for {u['effort']} effort" if u["effort"] else ""))
        if f := p["fortune"]:
            left = ", ".join(f"{g['count'] if 'count' in g else ''} {g['name']}".strip() for g in f["leaves"])
            if p["kind"] == "wild": print(f"     {f['name']} is one of them, {f['trait']}: {f['text']} It leaves {left} when it falls.")
            else: print(f"     {' or '.join(f['by'])} within {f['draws']} hexes come for it. After a day no more than {f['within']} hexes off they may take it, {f['chance']} in 100: one of them is then {f['trait']}. {f['text']}")
    for age in sorted({t["age"] for t in v["tracks"]}):
        print(f"  tracks of {'last night' if age == 0 else '%d nights ago' % (age + 1)}: " + ", ".join(f"{spot(t['at'])} to {spot(t['to'])} ({t['bodies']} {t['name']})" for t in v["tracks"] if t["age"] == age))
    for l in v["legions"]:
        print(f"{l['name']}{' and ' if l['stacks'] else ', alone,'}{', '.join(str(s['bodies']) + ' ' + s['name'] for s in l['stacks'])} at {spot(l['at'])}{' (camp)' if l['atCamp'] else ''}: effort {l['effort']['now']}/{l['effort']['max']}{', creeping (every step costs double)' if l['creeps'] else ''}{', on the way to ' + spot(l['goal']) if l['goal'] else ''}; a fight costs {v['costs']['fight']}, getting down {v['costs']['crouch']}; noticed {l['noticedAt']} hexes off")


def outside(p, v):
    land(v); print(stores(p.read("burden")["stores"]))


def short(name):
    return name.removeprefix("The ")


def road(v):
    """Where the camp is, or how far along, and what every way from here would make of them."""
    names, roads = {x["id"]: x for x in v["places"]}, {x["id"]: x for x in v["roads"]}
    w, at = v["way"], v["at"]
    if w: print(f"Day {v['day']}, on {roads[w['road']]['name']}, {days(w['gone'])} from {names[w['from']]['name']} and {days(w['left'])} from {names[w['to']]['name']}" + (". HALF OF YOU ARE WORN OUT" if w["worn"] else ". Somebody has nothing left, so you go half as far in a day" if w["limps"] else ""))
    else: print(f"Day {v['day']}, the camp stands at {at['name']}. {at['text']}")
    if w and w["met"]: print("  IN YOUR WAY: " + roams(w["met"]))
    for c in v["choices"]:
        r = roads[c["road"]]
        if c["order"] in ("road.slip", "road.fight"): print(f"  {c['order'][5:]}" + (f": {c['no']}" if c["no"] else "")); continue
        if c["order"] == "road.rest": print("  rest: " + (c["no"] or "a day where you are")); continue
        do = {"road.take": f"road {short(r['name']).split()[0].lower()}", "road.on": "on or go", "road.back": "back"}[c["order"]]
        print(f"  {do}: {r['name']} to {names[c['to']]['name']}, {days(c['days'])}, over {v['words'][r['ground']]}, {'water on the way' if r['water'] else 'NO WATER'}, {r['finds']}% of your food grows there." + (f" {r['text']}" if not w else ""))
        if c["roamers"]: print("     they say: " + roams(c["roamers"]))
        if c["no"]: print(f"     {c['no']}"); continue
        ahead(c["ahead"], back=c["order"] != "road.back")
    for x in v["places"]:
        if x["closed"]: print(f"  another place: {x['closed']}")
    print("  " + stores(v["stores"]))


def roams(r):
    return (f"{', '.join(str(x['bodies']) + ' ' + x['name'] for x in r['who'])} of level {r['level']} roam there until day {r['until']}, with {things(r['carry']) or 'nothing'}. "
            + (f"They would stand before you on day {r['day']} of the way; whoever is Light all through may slip past" if r["day"] else "They are gone before you get there"))


def ahead(a, back=True):
    """What a way would leave them with, and how far they could go on it and still come back."""
    print(f"     {'there after ' + days(a['days']) if a['arrives'] else 'YOU WOULD BE TURNED BACK after ' + days(a['turned']) + ', and be here again on the ' + str(a['days']) + '. day'}; at the worst somebody is {a['level']['name']}; "
          + (f"{a['who']} tired from day {a['tired']}" if a["tired"] else "nobody gets tired") + (f", somebody worn out on day {a['limps']}" if a["limps"] else "") + (f". You could go {days(a['return'])} and still come back" if back else "") + "".join(f". {x} WOULD NOT LIVE TO SEE IT" for x in a["lost"]))
    print(f"     then {stores(a['stores'])[8:]}")


def walked(p, r):
    """What came of an order on the road."""
    why = {"arrived": "You are there", "tired": f"{r['who']} gets weary", "worn": "Half of you have nothing left", "food": "There is little food left", "water": "There is little water left", "over": "", "met": "Somebody stands in your way, and has not heard you", "fight": "They have heard you coming", "day": "" if r["days"] else "You turn round"}[r["why"]]
    print(". ".join(x for x in (f"{days(r['days'])} went by" if r["days"] else "", why) if x))
    if r["place"] == "battle": field(p.read("battle"))
    elif not last(p): road(r["road"])


def onroad(p):
    return not fighting(p) and p.read("hero")["hero"]["place"] == "road"


def quests(v):
    if v["nothing"]: print(v["nothing"])
    if v["quests"]: print(f"A contract takes {days(v['takes'])}.")
    for n, q in enumerate(v["quests"], 1):
        what = {"fell": f"fell {q['need']} {q['of']}", "bring": f"bring {q['need']} {q['of']}", "ward": f"keep off the {q['of']}"}[q["asks"]]
        print(f"  {n} {q['name']}, {q['state']}: {what}, last heard of around {q['place']} at {spot(q['at'])}; {q['have']} of {q['need']}, {'you would have %d days' % q['left'] if q['state'] == 'offered' else '%d days left' % q['left']}. {q['text']} They give {q['pay']['count']} {q['pay']['name']}{' who come along' if q['pay']['joins'] else ''}." +  (f" `promise {n}`" + ("" if v["here"] else " in the camp") if q["state"] == "offered" else f" `deliver {n}`" if q["state"] == "ready" else f" It cannot be done any more: `deliver {n}` crosses it off, and that breaks your word: nobody asks you for anything for {days(v['shuns'])}" if q["state"] == "over" else ""))


def fighting(p):
    try: return bool(p.read("battle"))
    except Refused: return False


def ground(v, h):
    return v["legend"][v["rows"][h["r"]][h["q"] + h["r"] // 2]]


def deed(v, name):
    return find(v["deeds"], name, "name", "id")["id"]


def happened(v, told, before=None):
    """`before` is the page they were on, which knows the names of those who have gone since."""
    names = {p["id"]: f"{k} {p['name']}" for page in (before, v) if page for k, p in lettered(page).items()} | {g["id"]: g["name"] for g in v["goods"]}
    walked = [t for t in told if t["what"] == "moved"]
    if walked: print(f"  walked {' '.join(spot(t['at']) for t in walked)} for {sum(t['numbers']['effort'] for t in walked)} effort")
    for t in told:
        if t["what"] == "sighted": print(f"  SEEN: {names.get(t['whom'], t['whom'])} at {spot(t['at'])}")
        elif t["what"] == "used": print(f"  gathered {', '.join(f'{n} {names.get(g, g)}' for g, n in t['numbers'].items())}" if t["numbers"] else "  looked around from the top")
        elif t["what"] == "changed": print(f"  {spot(t['at'])} is {v['words'][ground(v, t['at'])]['name']} now")
        elif t["what"] == "foretold": print(f"  FORETOLD: something will begin at {spot(t['at'])}")
        elif t["what"] in ("came", "averted"): print(f"  {spot(t['at'])}: {'it has begun' if t['what'] == 'came' else 'what was foretold does not come'}")
        elif t["what"] == "watched": print(f"  {names.get(t['who'], t['who'])} watch you, and let you be")
        elif t["what"] == "willing": print(f"  {names.get(t['who'], t['who'])} would COME ALONG, today, if you walk up to them. `map` tells what they ask")
        elif t["what"] == "heard": print(f"  Somebody on the road tells of {names.get(t['who'], t['who'])} around {spot(t['at'])}")
        elif t["what"] == "found": print(f"  {names.get(t['who'], t['who'])} have found something at {spot(t['at'])}: one of them is not like the others any more")
        elif t["what"] == "held": print(f"  {names.get(t['who'], t['who'])} have fallen into a PIT at {spot(t['at'])} and sit there today")
        elif t["what"] == "shook": print(f"  The ground SHOOK somewhere around {spot(t['at'])}: {names.get(t['who'], 'something')} came up through the rock")
        elif t["what"] == "broke": print(f"  {names.get(t['who'], 'something')} went THROUGH the stone at {spot(t['at'])}, and the way is open")
        elif t["what"] == "eaten": print(f"  {names.get(t['whom'], 'something')} ate {t['numbers']['bodies']} of {names.get(t['who'], t['who'])} at {spot(t['at'])}")
        elif t["what"] == "fled": print(f"  {names.get(t['who'], t['who'])} have noticed you and RUN")
        elif t["what"] in ("attacked", "cornered"): print(f"  {names.get(t['who'], t['who'])} {'cannot get away and turn on you' if t['what'] == 'cornered' else 'COME AT YOU'}")
        elif t["what"] == "tracks": print(f"  TRACKS at {spot(t['at'])}")
        elif t["what"] == "stopped": print(f"  They stopped on the way to {spot(t['at'])} because of {names.get(t['whom'], 'it')}. `walk {spot(t['at'])}` goes on.")
        elif t["what"] == "barred": print("  the way is barred")
        elif t["what"] == "longer": print(f"  They stopped: that way is barred, and the way round costs {t['numbers']['effort']} effort. Order it again to take it.")
        elif t["what"] == "roamed": print(f"  {names.get(t['who'], t['who'])} moved to {spot(t['at'])}")
        elif t["what"] == "gone": print(f"  GONE: whoever was at {spot(t['at'])} is not there any more")


def notable(mark):
    kind, _, n = mark.partition("-")
    return {"first": "the first of its kind", "longest": "your longest fight", "narrowest": "your narrowest win", "largest": "your largest win",
            "won": f"{n} wins in a row", "lost": f"{n} losses in a row"}.get(kind, mark)


def needs(all): return ", ".join(f"{n['needs']} {n['name']} (have {n['have']})" for n in all)


def last(p):
    """The last page of a tale whose player is dead. True when it is one."""
    w = p.read("wounds")
    if not w["over"]: return False
    print(w["over"]); page(p, "wounds"); page(p, "renown"); return True


def deeds(x):
    return f"{x['name']}: {x['fights']} fights, {x['won']} won, {x['felled']} felled, fell {x['fell']} times. " + "; ".join({'captain': 'felled ' + (m['name'] or ''), 'alive': 'brought down ' + (m['name'] or '') + ' alive', 'greatest': 'felled a ' + (m['name'] or ''), 'last': 'stood last', 'fell': 'fell' + (' to ' + m['name'] if m['name'] else '')}[m['kind']] + ' at ' + m['where'] for m in x["memories"])


def mourn(p, w):
    """Whoever died and has not been parted from, with who did it and what they had done."""
    done = {x["who"]: x for x in p.read("renown")}
    for g in w["graves"]:
        if g["id"] in w["new"]: print(f"  *** {g['name']} IS DEAD, {'by ' + g['by'] if g['by'] else 'of a wound'}{' at ' + g['where'] if g['where'] else ' on the way'}. ***" + (f" {deeds(done[g['id']])}" if g["id"] in done else ""))


def risks(p):
    """Who marches one fall from death."""
    there = {x["id"] for x in p.read("people") if x["marches"]} | {"hero"}
    for w in p.read("wounds")["hurt"]:
        if w["deadly"] and w["who"] in there: print(f"  {w['name']} marches near death: " + ("THE NIGHTS OF ONE MORE CONTRACT KILL, without a fall too. Rest or tend first" if w["doomed"] else "ONE MORE FALL KILLS"))


def stepped(p, v):
    for x in v["stepped"]: print(f"  *** One of the {x['left']} of {x['called']} who came back steps forward: {person(next(y for y in p.read('people') if y['id'] == x['who']))} ***")


def outfit(p, rest):
    v = p.read("outfits"); price = lambda o: ", ".join([x for x in (needs(o["needs"]), f"{o['souls']} souls" if o["souls"] else "", f"{o['inStore']} in store" if o["inStore"] else "") if x]) or "nothing"
    for n, s in enumerate(v["stacks"], 1):
        if rest and rest[0] != str(n): continue
        print(f"  {n}. {s['bodies']} {s['name']} of level {s['level']}: " + "; ".join(f"{x['name']}: " + next((f"{o['name']}{'' if o['works'] else ' %d of %d, NOT WORKING YET' % (o['bodies'], o['of'])}" for o in x["offers"] if o["id"] == x["on"]), "-") for x in s["places"]))
        if rest:
            for x in s["places"]:
                for o in x["offers"]:
                    if not o["works"]: print(f"     {x['name']}, {o['name']}: {o['text']} ({'; '.join(g['text'] for g in o['gifts'])}). {o['why'] or 'For ' + price(o)}")


def page(p, name):
    v = p.read(name)
    if name == "camp":
        print((f"Day {v['day']}, {'on the road from' if v['hero']['place'] == 'road' else 'at'} {v['at']['name']}. " if v["at"] else "") + brief(v["hero"]) + ". " + ("" if v["troops"] else "nobody marches with you. ") + " ".join(v["notes"]))
        backs(p.read("burden"))
        for w in v["warnings"]: print(f"  ! {w}")
        if v["news"]: print("  learned: " + ", ".join(f"{x['who']} {x['xp']}{' each' if x['bodies'] > 1 else ''}" for x in v["news"]["lessons"]))
    elif name == "builds":
        for b in v: print(f"  {b['name']} ({b['who']}){' <- now' if b['worn'] else ''}: " + ", ".join(f"{k} {n}" for k, n in b["scores"].items() if n > 1) + "; " + ", ".join(x["name"] for x in b["nodes"] + b["skills"]) + (f"; {b['price']} souls" if b["price"] else "") + (f"; not now: {b['why']}" if b["why"] else ""))
        if not v: print("  no build is kept")
    elif name == "legion": legion(v)
    elif name == "burden": burden(v)
    elif name == "market": market(v)
    elif name == "altar": altar(v)
    elif name == "people":
        for x in v: print(f"  {person(x)}{'' if x['marches'] else ', rests'}{', %d points to spend' % x['points'] if x['points'] else ''}{', %d nodes to open' % x['nodes'] if x['nodes'] else ''}")
    elif name == "wounds":
        for w in v["hurt"]: print(f"  {w['name']}: {w['word']['name']} ({w['tier']} of {w['tiers']}), {w['health']}% less health. Well after {w['until']} nights in camp, worse after {w['left']} more on the march{'. ONE MORE FALL KILLS' if w['deadly'] else '. One more fall: ' + w['falls']}. {w['price']} souls make it a step better")
        for g in v["graves"]: print(f"  + {g['name']}, {g['kind'].split('.')[-1]} {g['level']}, died {'at ' + g['where'] if g['where'] else 'on the way'}{', by ' + g['by'] if g['by'] else ', of a wound'}. " + '; '.join(x['item']['name'] + {'home': ' came home', 'field': ' lies on that field', 'captain': ' is worn by ' + (x['by'] or 'a captain'), 'gone': ' is yours no more'}[x['where']] for x in g['left']))
        mourn(p, v)
        if not v["hurt"]: print("  nobody is hurt")
        print(f"  Whoever falls is {v['falls']} afterwards, and whoever ends a fight below {v['below']}% health is {v['low']}. Three nights in camp cost the best contract of the board")
    elif name == "pacts":
        print(f"  {v['places']['now']} of {v['places']['max']} pacts kept; one place more costs {v['price']} souls. A win brings {v['won']}, a defeat costs {v['lost']}")
        for x in v["people"]: print(f"  {x['name']}: {'serves' if x['bound'] else 'free'}, loyalty {x['loyalty']}/{x['most']} ({x['rank'] or 'no faith'}{', next ' + x['next'] + ' at ' + str(x['nextAt']) if x['next'] else ''}), {x['temper']['name']}: {x['temper']['text']} {'; '.join(g['text'] for g in x['gifts'])}{' WILL NOT MARCH' if x['refuses'] else ''} ({x['price']} souls bring {x['brings']})")
    elif name == "renown":
        for x in v: print("  " + deeds(x))
    elif name == "fusion":
        for x in v["people"]: print(f"  {x['name']}: {x['rung']}, {x['stars']} of {x['mostStars']} stars (+{x['strength']:g}%){'; the next takes %d people, and gives %g%%' % (x['takes'], x['next']) if x['takes'] else ''}{'; can rise for ' + needs(x['rises']) if x['rises'] else ''}{'; into them went ' + ', '.join(x['given']) if x['given'] else ''}")
        for r in v["book"]: print(f"  {' + '.join(k['name'] if k else '?' for k in r['of'])} -> {r['name'] or 'somebody'} ({r['rung']}){'; you have ' + str(len(r['ready'])) + ' who could' if r['ready'] else ''}")
    elif name == "companies":
        for n, c in enumerate(v["companies"], 1): print(f"  {n}. {c['called']} ({c['bodies']}): {c['fights']} fights, {c['won']} won, {c['felled']} felled{'; brought down ' + ', '.join(c['captains']) if c['captains'] else ''}{'; once %d of %d came back, %s' % (c['narrow']['left'], c['narrow']['of'], c['narrow']['where']) if c['narrow'] else ''}{'. If %d or fewer come back from a won fight, one may step forward (%d%%)' % (c['steps'], v['chance']) if c['steps'] else ''}")
        for c in v["lost"]: print(f"  + {c['called']}, {c['fights']} fights, {c['felled']} felled: nobody came back from {c['where']}{', ' + c['by'] + ' was the last they saw' if c['by'] else ''}")
        stepped(p, v)
    elif name == "standard":
        say = lambda gifts: "; ".join(g["text"] for g in gifts) or "nothing yet"
        who = next((x["name"] for x in p.read("people") if x["id"] == v["bearer"]), None)
        print("  the legion has no standard" if not v["name"] else f"  {v['name']}: " + (f"TAKEN by {v['taken']}; beat one of their captains and the cloth comes home, or cut a new one" if v["taken"] else f"carried by {who}" + ("" if v["flies"] else ", who does not march, so it does not fly")))
        for x in v["patterns"]: print(f"  {x['name']}{' (cut like this)' if x['on'] else ', for ' + needs(x['needs'])}: {x['text']} ({say(x['gifts'])})")
        for x in v["ribbons"]: print(f"  {x['name']} {x['rank']}/{x['ranks']}: {x['text']} {x['done']}{' of %d' % x['for'] if x['for'] else ''} so far; gives {say(x['gifts'])}" + (f", next {say(x['next'])} for {needs(x['needs'])}{' (READY)' if x['ready'] else ''}" if x["for"] else ""))
    elif name == "captures":
        for x in v["here"]: print(f"  {x['name']} ({letter(x['actor'])}): {x['chance']}% to serve you{', SEALED' if x['bound'] else ''}")
        for x in v["last"]: print(f"  {x['name']}: {x['chance']}%, {'serves you now' if x['who'] else 'got away'}")
        if v["here"]: print(f"  {v['perStatus']}% more for everything else that ails them")
        if v["likelier"]: print(f"  {v['likelier']}% likelier than at first, for those who got away")
    elif name == "contracts":
        b = p.read("hauls"); hauls = {h["contract"]: h for h in b["contracts"]}
        if v: print(f"Every contract takes {days(v[0]['days'])}.")
        if v: print(f"The next to barter, after {b['peddler']['fights']} fight{'' if b['peddler']['fights'] == 1 else 's'}: {wants(b['peddler'])}")
        for c in v:
            foes = ", ".join(f"{f['bodies']} {f['name']}{' (captain, %s)' % f['kind'].split('.')[-1] if f['elite'] else ''}{' in round %d' % f['late'] if f['late'] else ''}{''.join(' [%s: %s]' % (x['name'], x['value']) for x in f['facts'] if not good(x))}{bears(f['facts'])}" for f in c["foes"])
            print(f"{c['offer']} {c['level']}: {c['title']}. {foes}. {c['opening']['name']}. {'; '.join(t['name'] + ': ' + t['text'] for t in c['twists'])}"
                  f"\n   ground {', '.join(c['words'][g]['name'] for g in c['grounds'])}; {c['xp']} experience; {item(c['promised'])}\n   worn: {changes(c['changes'])}")
            haul(hauls[c["id"]], b["band"])
        if v: print(stores(b["stores"]))
    elif name == "hero":
        print(brief(v["hero"]))
        print("scores: " + ", ".join(f"{a['name']} {a['score']} ({a['gives']})" for a in v["attributes"]))
        if v["pools"]: print(f"  left: {pools(v)}")
        for n in v["numbers"]: print(f"  {n['name']} {n['value']}  <- {'; '.join(g['from'].split('.')[-1] + ' ' + g['text'] for g in n['gifts'])}")
        for s in v["skills"]: print(f"  skill {s['name']} ({s['slot']}){'' if s['open'] else ' NEEDS ' + s['needs']}{'' if s['carried'] or not s['open'] else ' STAYS HOME'}: {s['text']}")
        print(f"  places for {v['skillPlaces']} learned skills, {sum(s['carried'] and s['places'] for s in v['skills'])} taken; beginning anew costs {v['againPrice']} souls")
        for slot, i in v["worn"].items(): print(f"  {slot}: {item(i) if i else 'none'}")
        for n, i in enumerate(v["bag"], 1): print(f"  bag {n}: {item(i)}")
    elif name == "tree":
        names = {n["id"]: n["name"] for n in v["nodes"]}
        print(f"{v['points']} of {v['most']} could be opened now")
        for n in v["nodes"]:
            near = [names[b if a == n["id"] else a] for a, b in v["links"] if n["id"] in (a, b)]
            print(f"  {n['state']:6} {n['name']}{' (needs ' + n['needs'] + ')' if n['needs'] else ''}{' costs ' + needs(n['asks']) if n['asks'] else ''}: {n['text']} ~ {', '.join(near)}")
    elif name == "compendium":
        for c in v["creatures"]:
            print(f"{c['name']}: {c['text']} {c['habit'] or 'How they live nobody can say yet: seen on %d days of the %d it takes.' % (c['watched']['days'], c['watched']['of'])} " + ", ".join(f"{f['name']} {f['value']}" for f in c["facts"]))
            for s in c["skills"]: print(f"  {s['name']}: {s['text']}")
            for g in c["parts"]: print(f"  {g['have']} {g['name']}{', for the ' + ' and the '.join(g['uses']) if g['uses'] else ''}. {g['text']}")
            for h in c["where"]: print(f"  {h['bodies']} of level {h['level']} at {h['place']}, {spot(h['at'])}, {'they say' if h['hearsay'] else 'seen today' if h['ago'] == 0 else 'seen %d days ago' % h['ago']}")
            for r in c["recipes"]:
                print(f"  make {item(r['makes'])}\n     needs " + ", ".join(f"{n['needs']} {n['name']} (have {n['have']})" for n in r["needs"]) + f"; {'ready' if r['ready'] else 'not yet'}{'' if r['owned'] is None else ', yours is of level %d' % r['owned']}{', your %s goes into it' % r['from'] if r['from'] else ''}; worn: {changes(r['changes'])}")
        if v["unknown"]: print(f"{v['unknown']} more kinds live out there that nobody has seen.")
    elif name == "chronicle":
        called = lambda x: v["names"].get(x, x.split(".")[-1])
        for f in v["facts"]:
            n = ", ".join(f"{k} {x}" for k, x in f["numbers"].items() if x); w = ", ".join(f"{k} {called(x)}" for k, x in f["words"].items() if x and x != f["kind"])
            print(f"  day {f['day']}, {f['place']}: {f['kind']} ({', '.join(called(x) for x in f['who'])}) {w}{'; ' + n if n else ''}{' [' + ', '.join(notable(m) for m in f['notable']) + ']' if f['notable'] else ''}")
    elif name == "drop":
        if v["cost"]: print(v["cost"])
        for i in v["home"]: print(f"  came home: {item(i)}")
        for n, d in enumerate(v["items"], 1): print(f"  {n}. {item(d['item'])}\n     worn: {changes(d['changes'])}")
        b = p.read("burden")
        brought(b["last"]); backs(b)


def person(x):
    """Someone with a name, in one line."""
    rare = f", {x['rarity'].lower()}{' and shining' if x['shining'] else ''}" if x["rarity"] else ""
    return f"{x['name']}: {x['kind'].split('.')[-1]}{rare}, level {x['level']}; {', '.join(t['name'] + ' (' + t['text'] + ')' for t in x['traits']) or 'no trait'}{'; from ' + x['from'] if x['from'] else ''}{'; held fast' if x['locked'] else ''}"


def altar(v):
    print(f"{v['souls']} souls")
    for r in v["rites"]: print(f"  {r['id']}: {r['name']}. {r['text']} {r['one']} souls for one, {r['ten']} for ten{'; leans to %s for %d more contracts' % (r['element'], r['turns']) if r['element'] else ''}")
    for r in v["rungs"]: print(f"  {r['id']} {r['each']:g}%{'; for sure within %d calls' % r['sureIn'] if r['sureIn'] else ''}: {', '.join(k['name'] for k in r['kinds'])}")
    print("  bodies: " + (", ".join(f"{b['name']} {b['price']} souls (have {b['have']})" for b in v["bodies"]) or "no soul was taken yet"))
    print("  to make somebody of one: " + ", ".join(f"{b['name']} {b['price']} souls" for b in v["promotions"]))


def legion(v):
    """Who marches, what leading them costs, and who does not obey."""
    print(f"{v['free']['now']} of {v['free']['max']} free bodies taken (tier {v['freeBelow']} and above always ask). ")
    for x in v["leaders"]:
        where = f"leads {', '.join(str(i + 1) for i, s in enumerate(v['stacks']) if s['id'] in x['leads']) or 'nobody'}" if x["marches"] else f"rests"
        print(f"  {x['name']}, {x['kind'].split('.')[-1]} {x['level']}, {where}: " + ", ".join(f"{l['name']} {l['used']:g}/{l['has']:g}" for l in x["leadership"]))
    def stack(n, s):
        how = f"obey {s['control']:g}%" + (f", {s['short']} of them unled: 1 turn in {s['astray']:g} is their own{', strikes friends too' if s['wild'] else ''}{', act last' if s['late'] else ''}{', %d%% may leave' % s['leaves'] if s['leaves'] else ''}" if s["short"] else "")
        print(f"  {n}. {s['bodies']} {s['name']}{lent(s)} of level {s['level']} (tier {s['tier']}; each asks {', '.join('%g %s' % (a['amount'], a['name']) for a in s['asks'])}): {s['covered']} free, {s['led']} led; {how}")
    for n, s in enumerate(v["stacks"], 1): stack(n, s)
    for n, o in enumerate(v["others"], 1):
        print(f"resting {n}: {o['name']}")
        for m, s in enumerate(o["stacks"], 1): stack(f"{n}.{m}", s)
    if a := v["after"]:
        for what, text in (("fell", "dead for good"), ("left", "walked away")):
            if a[what]: print(f"{text}: " + ", ".join(f"{c['bodies']} {c['name']}" for c in a[what]))
        if a["down"]: print("fell: " + ", ".join(d["name"] + (", and is DEAD" if d["dead"] else ", and lives") for d in a["down"]))
        if a["yielded"]: print(f"{a['yielded']['bodies']} {a['yielded']['name']} lay down their arms and would march with you (accept)")


def arrange(p, words):
    """A command about stacks: its name and what it is given."""
    do, rest, v = words[0], words[1:], p.read("legion")
    def stack(n): return (v["others"][int(n.split(".")[0]) - 1]["stacks"][int(n.split(".")[1]) - 1] if "." in n else v["stacks"][int(n) - 1])["id"]
    if do == "places": return "legion.order", {"stacks": [stack(n) for n in rest]}
    if do == "split": return "legion.split", {"stack": stack(rest[0]), "bodies": int(rest[1])}
    if do == "join": return "legion.join", {"stack": stack(rest[0]), "into": stack(rest[1])}
    if do == "send": return "legion.send", {"stack": stack(rest[0]), "bodies": int(rest[1]), "legion": {"new": "new", "home": None}[rest[2]] if rest[2] in ("new", "home") else v["others"][int(rest[2]) - 1]["id"]}
    if do in ("march", "rest"): return "legion.station", {"who": someone(p, rest[0]), "marches": do == "march"}
    if do == "lead": return "legion.lead", {"stack": stack(rest[0]), "who": someone(p, rest[1])}
    if do == "promote": return "altar.promote", {"stack": stack(rest[0])}
    if do == "muster": return "altar.bodies", {"species": find(p.read("altar")["bodies"], rest[0], "kind", "name")["kind"], "bodies": int(rest[1])}
    return "legion.accept", {"bodies": int(rest[0])}


def someone(p, text):
    return "hero" if text == "hero" else find(p.read("people"), text, "name")["id"]


STACKS = ("places", "split", "join", "send", "accept", "march", "rest", "lead")


def things(list, sep=", "):
    return sep.join(f"{t['n']} {t['name']}" for t in list)


def level(l):
    return l["name"] + (f" ({', '.join(l['takes'])})" if l["takes"] else "")


def why(g):
    """How a peddler takes a good: what they crave stands out."""
    said = {"craved": "CRAVED", "enough": "they have enough", "tiring": "they tire of it"}
    return f" ({', '.join(said[w] for w in g['why'])})" if g["why"] else ""


def days(n):
    return f"{n:g} day{'' if n == 1 else 's'}"


def owed(g):
    """What somebody in the camp waits for."""
    if not (o := g.get("promise")): return ""
    left = f"{o['short']} still needed" if o["short"] else "you have them"
    return f" [PROMISED: {o['n']}, {left}, {'they wait ' + days(o['days']) if o['days'] else 'due today'}]"


def bar(share):
    """How much of the best there is, as a picture. Nobody knows an amount."""
    return "[" + "#" * max(1 if share else 0, round(share / 10)) + "." * (10 - max(1 if share else 0, round(share / 10))) + "]"


def ways(all):
    """What they would take for something, in kind."""
    each = [" and ".join((f"all {t['n']} {t['name']}" if t["n"] > 1 else f"your one {t['name']}") if t["all"] else f"{t['n']} {t['name']}" if t["id"].startswith("good.") else f"your {t['name']}" for t in way) for way in all]
    return "they would take " + ", or ".join(each) if each else "all you carry would not do"


def who(b, short=True):
    """Somebody in the line. Who is lent for a fight is told apart, as on the page of the legion."""
    if b["id"] == "hero" and short: return "H"
    return f"{b['bodies']} {b['name']}{lent(b, ', who carry too')}"


def lent(b, also=""):
    return f" (and {b['lent']} lent for a fight{also})" if b["lent"] > 0 else f" ({-b['lent']} of them stay out of it)" if b["lent"] < 0 else ""


def backs(v):
    """One line: who is how full, what lies on the ground, and who comes next."""
    full = [f"{who(b)} {b['share']}% {level(b['level'])}" for b in v["line"]]
    p = v["peddler"]
    print("backs: " + "; ".join(full) + (f". On the ground: {things(v['ground'])}, gone when the next fight begins" if v["ground"] else "")
          + f". {p['name']} {'is here to barter (market)' if p['fights'] == 0 else 'comes to barter after %d more fight%s' % (p['fights'], '' if p['fights'] == 1 else 's')}")
    print(stores(v["stores"]))


def stores(s):
    """What is always in sight: food, water, and how fresh they are."""
    soon = [f"{x['n']} {x['name']} {'tonight' if x['nights'] == 1 else 'in %d nights' % x['nights']}" for x in s["soon"]]
    return (f"stores: food for {s['food']:g} day{'' if s['food'] == 1 else 's'}, water for {s['water']:g}; " + (f"the weariest is {s['weariest']}, {s['fresh']}% fresh" if s["fresh"] < 100 else "everybody is fresh") + (f"; the hungriest has {s['fed']}% of their fill" if s["fed"] < 100 else "")
            + (f". Goes bad: {', '.join(soon)}" if soon else "") + (f". WENT BAD: {things(s['spoilt'])}" if s["spoilt"] else ""))


def nights(now, then):
    """What days to come would take, from the burden page as it is and as it would be."""
    a, b, had = now["stores"], then["stores"], {x["id"]: x for x in now["line"]}
    print(f"  food for {a['food']:g} -> {b['food']:g} days, water for {a['water']:g} -> {b['water']:g}" + (f"; {things(b['spoilt'])} would go bad" if b["spoilt"] and b["spoilt"] != a["spoilt"] else ""))
    for x in then["line"]:
        was = {q["id"]: q["left"] for q in had[x["id"]]["pools"]} if x["id"] in had else {}
        print(f"  {who(x)}: " + ", ".join(f"{q['name']} {was.get(q['id'], q['left'])} -> {q['left']} of {q['most']}{' ' + q['status']['name'].upper() if q['status'] else ''}" for q in x["pools"]))


def haul(h, now):
    """What there is to win on their backs, and what it would make of the band."""
    print("   they carry " + (", ".join(f"{g['n']} {g['name']}{why(g)}{owed(g)}" for g in h["goods"]) or "nothing") + f". It brings {bar(h['share'])}{' the most of the three' if h['share'] == 100 else ''}")
    print(f"   the backs: {now['share']}% -> {h['band']['share']}% {h['band']['level']['name']}. " + "; ".join(f"{who(b)} {b['share']}% {level(b['level'])}" for b in h["line"]) + (f". Would stay behind: {things(h['left'])}" if h["left"] else ""))
    print(f"   home with it: {stores(h['home'])[8:]}")


def brought(last):
    """What the last fight did to what is carried."""
    if not last: return
    parts = [(last["taken"], "off their backs"), (last["parts"], "off their bodies"), (last["stolen"], "CARRIED OFF by an enemy"), (last["lost"], "left behind on the lost field"), (last["gone"], "gone with those who left")]
    print("the fight: " + ("; ".join(f"{things(t)} {text}" for t, text in parts if t) or "brought nothing to carry"))


def wants(p):
    return f"{p['name']} craves {', '.join(g['name'] for g in p['craves'])}; has enough of {', '.join(g['name'] for g in p['enough'])}; tires a little after every {p['step']} of a good"


def coming(v):
    """Who barters now, and who comes next."""
    for p in (v["peddler"], v["after"]):
        if p: print(("here now: " if p["fights"] == 0 else f"after {p['fights']} more fight{'' if p['fights'] == 1 else 's'}: ") + wants(p))


def pools(x):
    """What somebody has left of whatever they spend, and what it does to them to have little."""
    return ", ".join(f"{p['name']} {p['left']}/{p['most']}" + (f" {p['status']['name'].upper()} ({', '.join(p['takes'])})" if p["status"] else "") for p in x["pools"])


def burden(v):
    """The line of march."""
    brought(v["last"])
    for n, b in enumerate(v["line"]):
        pack = ", ".join(f"{c['n']} {c['name']}{' (%s by hand)' % ('all' if c['byHand'] == c['n'] else c['byHand']) if c['byHand'] else ''}" for c in b["pack"])
        print(f"  {'H' if b['id'] == 'hero' else n}. {who(b, short=False)}: {b['share']}% {level(b['level'])}; {pools(b)}; load {b['load']['used']:g}/{b['load']['has']:g}, slots {b['slots']['used']:g}/{b['slots']['has']:g}: {pack or 'nothing'}"
              + (f". Past {b['level']['upTo']}%: {level(b['next'])}" if b["next"] else ""))
    for g in v["goods"]:
        if g["promise"]: print(f"  {g['name']}, {g['n']} on your backs{owed(g)}")
    for l in v["ground"]: print(f"  on the ground: {l['n']} {l['name']} ({'spoils' if l['from'] == 'spoils' else 'yours'}, {'put down' if l['byHand'] else 'no room'})")
    if v["ground"]: print("  what lies on the ground is gone when the next fight begins")
    s = v["stores"]
    print(f"  in a day they eat {s['eats']:g} rations and drink {s['drinks']:g}: " + ", ".join(f"{who(b)} {b['eats']:g} and {b['drinks']:g}" for b in sorted(v["line"], key=lambda b: -b["eats"])))
    print("  " + stores(s))
    coming(v)


def wares(v):
    for g in v["goods"] + v["gear"]:
        best = [f"{h['each']:g} {h['name']}" for h in g["best"]]
        print(f"  {g['name']}, {g['n']} on your backs ({', '.join(g['tags']) or 'plain'}): weighs {g['weight']}, {g['perSlot']} to a slot. One body holds: {', '.join(dict.fromkeys(best))}")


def market(v):
    coming(v)
    for n, g in enumerate(v["gear"], 1): print(f"  cart {n}: {item(g['item'])}\n     for it {ways(g['ways'])}\n     worn: {changes(g['changes'])}")
    for h in v["people"]: print(f"  {h['bodies']} {h['name']} would march along. {h['text']}\n     for one {ways(h['ways'])}")
    for f in v["food"]: print(f"  {f['n']} {f['name']}, for you {f['days']:g} days. {f['text']}\n     for one {ways(f['ways'])}")
    for y in v["yours"]: print(f"  yours: {bar(y['share'])} {y['have']} {y['name']}{why(y)}, less after {y['until']}{owed(y)}")
    for n, s in enumerate(v["spare"], 1): print(f"  yours: {bar(s['share'])} bag {n} {s['item']['name']}")


STAND = {"far": "far too little", "nearly": "nearly level", "level": "level: they would agree", "over": "they would agree, and you give TOO MUCH: nothing comes back for it"}


def scale(v):
    """A barter before it is made."""
    s = v["scale"]
    for side, text in (("give", "give"), ("take", "take")):
        for l in s[side]: print(f"  {text} {l['n']} {l['name']}{why(l)}")
    for l in s["give"]:
        if o := l["promise"]: print(f"  YOUR WORD: {l['name']} is promised, {o['n']} of it; with this {o['n'] - o['short']} would be left")
    left = round((s["tips"] + 100) / 10)
    print(f"  the scale: yours {'-' * (20 - left)}^{'-' * left} theirs, {STAND[s['stand']]}")
    if e := s["even"]: print("  even: " + "; ".join(x for x in (f"add {things(e['add'])}" if e["add"] else "", f"take back {things(e['back'])}" if e["back"] else "") if x))
    elif not s["level"]: print("  even: all you carry would not do")
    if s["ground"]: print(f"  then on the ground: {things(s['ground'])}")
    print("  then " + "; ".join(f"{who(b)} {b['share']}% {level(b['level'])}" for b in v["burden"]["line"]))


def load(p, words):
    """A command about packs: its name and what it is given."""
    do, rest = words[0], list(words[1:])
    if do == "pack": return "band.auto", {}
    v = p.read("burden")
    def place(t): return "ground" if t == "ground" else "hero" if t.upper() == "H" else v["line"][int(t)]["id"]
    if rest[0] == "bag": what, n, rest = {"item": p.read("hero")["bag"][int(rest[1]) - 1]["id"]}, 1, rest[2:]
    else:
        g = find(v["goods"] + [l for l in v["ground"] if l["gear"]], rest[1], "id", "name")
        lies = sum(l["n"] for l in v["ground"] if l["id"] == g["id"]) if rest[2] == "ground" else sum(c["n"] for b in v["line"] if b["id"] == place(rest[2]) for c in b["pack"] if c["id"] == g["id"])
        what, n, rest = {"item" if g.get("gear") else "good": g["id"]}, lies if rest[0] == "all" else int(rest[0]), rest[2:]
    return "band.move", what | {"n": n, "from": place(rest[0]), "to": place(rest[1])}


def deal(p, words):
    """Both sides of a barter."""
    words = list(words[1:])
    even = words[-1:] == ["even"]
    if even: words.pop()
    mine, theirs = (words[:words.index("for")], words[words.index("for") + 1:]) if "for" in words else (words, [])
    v = p.read("market")
    give, take = {"goods": {}, "items": []}, {"items": [], "bodies": {}, "goods": {}}
    while mine:
        if mine[0] == "bag": give["items"].append(v["spare"][int(mine[1]) - 1]["item"]["id"])
        else: give["goods"][find(v["yours"], mine[1], "id", "name")["id"]] = int(mine[0])
        mine = mine[2:]
    while theirs:
        if len(theirs) > 1 and not theirs[1].isdigit():
            what = find([{"id": h["kind"], "name": h["name"], "of": "bodies"} for h in v["people"]] + [f | {"of": "goods"} for f in v["food"]], theirs[1], "id", "name")
            take[what["of"]][what["id"]] = int(theirs[0]); theirs = theirs[2:]
        else: take["items"].append(v["gear"][int(theirs[0]) - 1]["item"]["id"]); theirs = theirs[1:]
    if even and (e := p.preview("market.barter", give=give, take=take)["scale"]["even"]):
        for sign, list_ in ((1, e["add"]), (-1, e["back"])):
            for t in list_:
                if t["id"].startswith("good."): give["goods"][t["id"]] = give["goods"].get(t["id"], 0) + sign * t["n"]
                elif sign > 0: give["items"].append(t["id"])
                else: give["items"].remove(t["id"])
    return {"give": give, "take": take}


def act(p, words):
    """Carries out one command, says what came of it, and gives back what the log keeps."""
    do, rest = words[0], words[1:]
    if do == "road" and not rest: road(p.read("road"))
    elif do in ("road", "try") and rest and (do == "road" or rest[0] == "road"):
        v = p.read("road"); names = {x["id"]: x["name"] for x in v["places"] + v["roads"]}
        taken = find([c | {"name": short(names[c["road"]]), "place": names[c["to"]]} for c in v["choices"]], " ".join(rest if do == "road" else rest[1:]), "name", "place")
        if do == "road": r = p.send("road.take", road=taken["road"]); walked(p, r); return {"why": r["why"]}
        ahead(p.preview("road.take", road=taken["road"]))
        nights(p.read("burden"), p.call("preview", command="road.take", give={"road": taken["road"]}, page="burden"))
    elif do in ("on", "go", "rest", "back", "slip", "fight") and not rest and onroad(p): r = p.send(f"road.{do}"); walked(p, r); return {"why": r["why"]}
    elif do == "try" and rest and rest[0] == "barter": scale(p.preview("market.barter", **deal(p, rest)))
    elif do == "try" and rest and rest[0] in ("move", "pack"): command, give = load(p, rest); burden(p.preview(command, **give))
    elif do == "barter":
        give = deal(p, words); scale(p.preview("market.barter", **give)); p.send("market.barter", **give)
        return {"barter": give}
    elif do in ("move", "pack"): command, give = load(p, words); burden(p.send(command, **give))
    elif do == "goods": wares(p.read("burden"))
    elif do == "saves":
        for s in p.read("title")["saves"]: print(f"{s['id']}  {brief(s['hero'])}. {s['note']}")
    elif do == "open":
        p.send("save.open", save=rest[0])
        if not last(p): page(p, "camp")
    elif do == "new":
        c = p.read("creation")
        if len(rest) < 3:
            for x in c["species"]: print(f"  {x['id'].split('.')[-1]}: {x['gift']}")
            for w in c["weapons"]: print(f"  {w['base'].split('.')[-1]}: {'; '.join(g['text'] for g in w['gifts'])}")
            print(f"  {c['points']} points on top of 1 each, {c['maximum']} at most: " + "; ".join(f"{x['id']} ({x['gives']})" for x in c["attributes"]))
            print("  stacks: " + ", ".join(x["kind"].split(".")[-1] for x in c["stacks"]))
            raise Refused("new NAME SPECIES WEAPON|none [STACK] SCORE=N...")
        scores = {a["id"]: 1 for a in c["attributes"]}
        stack = None
        for s in rest[3:]:
            if "=" in s: name, n = s.split("="); scores[find(c["attributes"], name, "id")["id"]] = int(n)
            else: stack = find(c["stacks"], s, "kind", "name")["kind"]
        weapon = None if rest[2] == "none" else find(c["weapons"], rest[2], "base", "name")["base"]
        p.send("hero.create", name=rest[0], species=find(c["species"], rest[1], "id")["id"], weapon=weapon, attributes=scores, stack=stack)
        page(p, "camp")
    elif do in ("camp", "hero", "tree", "legion", "altar", "people", "wounds", "pacts", "renown", "captures", "fusion", "companies", "standard", "burden", "market"): page(p, do)
    elif do == "fly": p.send("standard.raise", pattern=find(p.read("standard")["patterns"], rest[0], "id", "name")["id"], who=someone(p, rest[1]), name=" ".join(rest[2:]) or None); page(p, "standard")
    elif do == "bear": p.send("standard.bear", who=someone(p, rest[0])); page(p, "standard")
    elif do == "sew": p.send("standard.sew", ribbon=find(p.read("standard")["ribbons"], rest[0], "id", "name")["id"]); page(p, "standard")
    elif do == "outfit": outfit(p, rest)
    elif do in ("give", "fill", "strip", "christen") or do == "try" and rest and rest[0] == "give":
        words_ = rest if do == "try" else words; stacks = p.read("outfits")["stacks"]; s = stacks[int(words_[1]) - 1]; what = " ".join(words_[2:])
        if words_[0] == "give":
            o = find([o for x in s["places"] for o in x["offers"]], what, "id", "name")
            (p.preview if do == "try" else p.send)("outfit.give", stack=s["stack"], id=o["id"])
        elif do == "fill": p.send("outfit.fill", stack=s["stack"])
        elif do == "strip": p.send("outfit.take", stack=s["stack"], place=what)
        else: p.send("company.name", stack=s["stack"], name=what); return page(p, "companies")
        outfit(p, [words_[1]])
    elif do == "try" and rest and rest[0] == "star":
        who = someone(p, rest[1]); seen = p.preview("fusion.star", who=who, given=[someone(p, w) for w in rest[2:]])
        print("  " + next(f"{x['name']} would have {x['stars']} of {x['mostStars']} stars (+{x['strength']:g}%)" for x in seen["people"] if x["who"] == who) + "; gone for good: " + "; ".join(person(next(y for y in p.read("people") if y["id"] == someone(p, w))) for w in rest[2:]))
    elif do == "star": p.send("fusion.star", who=someone(p, rest[0]), given=[someone(p, w) for w in rest[1:]]); page(p, "fusion")
    elif do == "rise": p.send("fusion.rise", who=someone(p, rest[0])); page(p, "fusion")
    elif do == "fuse" or do == "try" and rest and rest[0] == "fuse":
        a, b, *keep = rest[1:] if do == "try" else rest
        give = {"first": someone(p, a), "second": someone(p, b)}; seen = p.preview("fusion.make", **give)
        give["keep"] = [find([x | x["word"] for x in seen["picks"]], k, "trait", "name")["trait"] for k in keep]; seen = p.preview("fusion.make", **give)
        print(f"  {seen['name'] or 'somebody nobody has made yet'}, {seen['rung']}, of level {seen['level']} (what the two had learned is gone), {seen['traits']} traits{', for ' + needs(seen['needs']) if seen['needs'] else ''}. " + "; ".join(f"{'KEPT ' if x['picked'] else ''}{x['word']['name']} ({needs(x['needs'])})" for x in seen["picks"]))
        if do == "fuse": p.send("fusion.make", **give); page(p, "people")
    elif do == "tend": p.send("wound.tend", who=someone(p, rest[0])); page(p, "wounds")
    elif do == "farewell": mourn(p, p.read("wounds")); p.send("wound.farewell")
    elif do == "stay":
        for _ in range(int(rest[0]) if rest else 1): p.send("camp.rest")
        page(p, "wounds")
    elif do in ("bind", "release", "honour"): p.send({"bind": "pact.bind", "release": "pact.release", "honour": "pact.ritual"}[do], who=someone(p, rest[0])); page(p, "pacts")
    elif do == "room": p.send("pact.place"); page(p, "pacts")
    elif do == "patron":
        if rest: p.send("patron.free") if rest[0] == "nobody" else p.send("patron.name", who=someone(p, rest[0]))
        v = p.read("patron"); print(f"  patron: {next((l['name'] for l in v['lends'] if l['who'] == v['who']), 'nobody')}, who does not march as long as they are one (`patron nobody` lets them go); naming one costs {v['price']} souls. " + "; ".join(f"{l['name']} lends {l['power']:g}% {l['element']['name']}, {l['guard']:g}% guard" for l in v["lends"]))
    elif do == "of":
        p.who = someone(p, rest[0])
        try: return act(p, rest[1:])
        finally: p.who = None
    elif do == "call":
        r = p.send("altar.call", rite=find(p.read("altar")["rites"], rest[0], "id", "name")["id"], count=int(rest[1]) if rest[1:] else 1)
        for x in r["came"]: print("  " + person(x))
        return {"came": [(x["kind"], x["rarity"]) for x in r["came"]], "souls": r["altar"]["souls"]}
    elif do == "muster": command, give = arrange(p, words); altar(p.send(command, **give)); outfit(p, [])
    elif do == "try" and rest and rest[0] == "muster": command, give = arrange(p, rest); altar(p.preview(command, **give))
    elif do == "promote": command, give = arrange(p, words); print("  " + person(p.send(command, **give)))
    elif do == "rename": p.send("person.name", who=someone(p, rest[0]), name=" ".join(rest[1:])); page(p, "people")
    elif do == "lock": p.send("person.lock", who=someone(p, rest[0])); page(p, "people")
    elif do in STACKS:
        command, give = arrange(p, words); legion(p.send(command, **give))
        if do == "march": risks(p)
    elif do == "try" and rest and rest[0] in ("take", "night", "stay"):
        give = None
        if rest[0] == "take":
            taken = find(p.read("contracts"), rest[1], "offer", "title"); give = {"contract": taken["id"]}
            print(f"{taken['title']} takes {days(taken['days'])}.")
            for w in p.read("camp")["warnings"]: print(f"  ! {w}")
        nights(p.read("burden"), p.call("preview", command={"take": "contract.take", "night": "land.end", "stay": "camp.rest"}[rest[0]], give=give, page="burden"))
    elif do == "try" and rest and rest[0] in STACKS: command, give = arrange(p, rest); legion(p.preview(command, **give))
    elif do == "board": page(p, "contracts"); risks(p)
    elif do == "take":
        taken, warnings = find(p.read("contracts"), rest[0], "offer", "title"), p.read("camp")["warnings"]
        p.send("contract.take", contract=taken["id"])
        print(f"It takes {days(taken['days'])}.")
        for w in warnings: print(f"  ! {w}")
        v = p.read("battle")
        if v["before"]: told(v, v["before"]["events"])
        field(v)
    elif do == "creatures": page(p, "compendium")
    elif do == "chronicle": page(p, "chronicle")
    elif do in ("sets", "feed"):
        v = p.send("set.feed", set=find(p.read("sets"), " ".join(rest), "id", "name")["id"]) if do == "feed" else p.read("sets")
        for x in v:
            print(f"  {x['name']}: " + " and ".join(f"{w['name']}{' (worn)' if w['worn'] else ' (in the bag)' if w['have'] else ' (not made yet)'}" for w in x["pieces"]) + f". {x['does'] if x['whole'] else 'Worn together: ' + x['does']}" + (f" `feed {x['id'].split('.')[-1]}`: {x['next']} For " + ", ".join(f"{n['needs']} {n['name']} (have {n['have']})" for n in x["needs"]) if x["next"] else ""))
    elif do == "make":
        r = find([r for c in p.read("compendium")["creatures"] for r in c["recipes"]], " ".join(rest), "id"); p.send("good.make", recipe=r["id"])
        page(p, "hero"); return {"made": r["makes"]["name"]}
    elif do == "what":
        try: words = [{"id": k, **w} for k, w in p.read("battle")["words"].items()]
        except Refused: words = ([{"id": k, **w} for k, w in p.read("map")["words"].items()] if p.read("hero")["hero"]["place"] == "map" else []) + p.read("hero")["skills"] + [s for c in p.read("compendium")["creatures"] for s in c["skills"]]
        # A skill and the status it gives may share a name; then both are told.
        sought = " ".join(rest).lower().replace(" ", "-"); same = [w for w in words if w["id"].split(".")[-1] == sought] or [find(words, sought, "id", "name")]
        for w in {w["text"]: w for w in same}.values(): print(f"  {w['name']}: {w['text']}")
    elif do in ("out", "map", "home"):
        if do == "home":
            v = p.read("map"); way = None if v["legions"][0]["atCamp"] else p.preview("land.go", to=v["camp"])
            if way: raise Refused(f"the camp is {way['effort']} effort away" + (f", nights at {' '.join(spot(h) for h in way['nights'])}" if way["nights"] else "") + f". `walk {spot(v['camp'])}` goes there")
            p.send("land.leave"); page(p, "camp"); return
        if do == "out": p.send("land.enter")
        outside(p, p.read("map"))
    elif do == "lands":
        for l in p.read("lands")["lands"]:
            when = "nobody has been there" if l["ago"] is None else "left today" if l["ago"] == 0 else f"left {l['ago']} days ago"
            print(f"  {l['name']}: {l['text']} " + (l["closed"] or f"{when}, {l['seen']} of {l['parts']} parts seen" + (f", home of {' and '.join(k.split('.')[-1] for k in l['kinds'])}" if l["kinds"] else "")))
    elif do == "deeds":
        v = p.read("map")
        for d in v["deeds"]: print(f"  {d['name'].lower()} ({d['effort']} effort{'' if d['can'] else ', NOBODY CAN: it takes ' + ' or '.join(d['from'])}): {d['text']} " + "; ".join(f"{v['words'][a]['name']} becomes {v['words'][b]['name']}" for a, b in d["makes"].items()))
    elif do in ("burn", "freeze", "smash", "clear", "dig"):
        r = p.send("land.do", deed=deed(p.read("map"), do), to=hexed(rest[0])); happened(r["map"], r["told"]); outside(p, r["map"])
        return {"day": r["map"]["day"], "told": r["told"]}
    elif do in ("walk", "creep", "rise", "halt", "night", "use") and (do != "use" or not fighting(p)):
        give = {"to": hexed(rest[0])} if do == "walk" else {"creeps": do == "creep"} if do in ("creep", "rise") else {}
        if do == "use":
            thing = lettered(p.read("map")).get(rest[0])
            if not thing or not thing["uses"]: raise Refused("nothing can be done with that")
            fits = [u for u in thing["uses"] if not rest[1:] or (u["deed"] or "hand").lower() == rest[1]]
            if not fits: raise Refused(f"nobody can {rest[1]} that; there is " + ", ".join((u["deed"] or "hand").lower() for u in thing["uses"]))
            give = {"thing": thing["id"], "with": fits[0]["with"]}
        before = p.read("map")
        r = p.send({"walk": "land.go", "creep": "land.creep", "rise": "land.creep", "halt": "land.halt", "night": "land.end", "use": "land.use"}[do], **give)
        happened(r["map"], r["told"], before)
        if r["place"] == "battle":
            v = p.read("battle")
            if v["before"]: told(v, v["before"]["events"])
            field(v)
        else: outside(p, r["map"])
        if do == "use": backs(p.read("burden"))
        return {"day": r["map"]["day"], "told": r["told"]}
    elif do == "on":
        # Night after night on the way, until they are there or something happens.
        quiet = {"moved", "roamed", "changed", "tracks"}
        for _ in range(20):
            before = p.read("map")
            if not before["legions"][0]["goal"]: raise Refused("nobody is on the way: `walk C,R` first")
            r = p.send("land.end"); happened(r["map"], r["told"], before)
            if r["place"] == "battle": field(p.read("battle")); return
            if not r["map"]["legions"][0]["goal"] or any(t["what"] not in quiet for t in r["told"]): break
        outside(p, r["map"])
    elif do == "welcome":
        met = lettered(p.read("map")).get(rest[0])
        if not met: raise Refused("nobody by that letter")
        outside(p, p.send("land.welcome", whom=met["id"], **({"bodies": int(rest[1])} if rest[1:] else {}))["map"])
    elif do == "try" and rest[0] == "welcome":
        met = lettered(p.read("map")).get(rest[1])
        if not met: raise Refused("nobody by that letter")
        v = p.preview("land.welcome", whom=met["id"], **({"bodies": int(rest[2])} if rest[2:] else {})); print(f"  {v['bodies']} of {v['of']} for {v['souls']} souls; {v['left']} are left")
    elif do == "quests": quests(p.read("quests"))
    elif do in ("promise", "deliver"):
        q = p.read("quests")["quests"]; n = int(rest[0]) - 1
        if not 0 <= n < len(q): raise Refused("there is no such number in `quests`")
        v = p.send("quest.take" if do == "promise" else "quest.close", quest=q[n]["id"])
        print("You have given your word." if do == "promise" else f"They thank you: {q[n]['pay']['count']} {q[n]['pay']['name']}{' come along' if q[n]['pay']['joins'] else ''}." if q[n]["state"] == "ready" else "You have broken your word.")
        quests(v)
    elif do == "attack":
        met = lettered(p.read("map")).get(rest[0])
        if not met: raise Refused("nobody by that letter")
        p.send("land.meet", whom=met["id"]); v = p.read("battle")
        if v["before"]: told(v, v["before"]["events"])
        field(v)
    elif do == "look": field(p.read("battle"))
    elif do == "plans": plans(p.read("battle"))
    elif do == "down" and rest or do == "try" and rest[0] == "down" and rest[1:]:
        v, chosen = p.read("battle"), (rest if do == "down" else rest[1:])
        bears = [a["id"] for a in v["actors"] if a["side"] == "warband" and (a["carries"] or a["down"])]
        who = bears if chosen == ["all"] else [] if chosen == ["nobody"] else [next((i for i, t in tags(v).items() if t == w.upper()), w) for w in chosen]
        if do == "try": field(p.preview("battle.down", who=who)); return
        r = p.send("battle.down", who=who); told(r["view"], r["events"]); field(r["view"])
        return {"down": who}
    elif do == "try" and rest[0] in ("burn", "freeze", "smash", "clear", "dig"):
        v = p.read("map"); d = p.preview("land.do", deed=deed(v, rest[0]), to=hexed(rest[1])); print(f"  {v['words'][d['makes']]['name']}, for {d['effort']} effort" + (f"; leaves {', '.join(str(g['have']) + ' ' + g['name'] for g in d['gives'])}" if d["gives"] else "") + (f"; may burn tonight: {' '.join(spot(h) for h in d['threatened'])}" if d["threatened"] else ""))
    elif do == "try" and rest[0] == "attack":
        v = p.read("map"); whom = lettered(v).get(rest[1]) or {"id": rest[1]}; m = p.preview("land.meet", whom=whom["id"])
        print(f"  a fight with {whom['bodies']} {whom['name']} of level {whom['level']}, for {v['costs']['fight']} of {v['legions'][0]['effort']['now']} effort; {'they are found resting' if m['resting'] else 'they come at you'}. The field: {', '.join(str(g['count']) + ' ' + g['name'] for g in m['field']) or 'open ground'}" + "".join(f". {b['bodies']} {next(p['name'] for p in v['pieces'] if p['id'] == b['id'])} right beside them will be IN IT too" for b in m["beside"]))
    elif do == "try" and rest[0] == "walk":
        way = p.preview("land.go", to=hexed(rest[1])); print(f"  {' '.join(spot(h) for h in way['path'])}: {way['effort']} effort" + (f", nights at {' '.join(spot(h) for h in way['nights'])}" if way["nights"] else ", today") + f"; {way['left']} effort at hand there")
    elif do == "try":
        v = p.read("battle"); said = order(v, rest); seen = p.preview("battle.act", **said); print(f"  {' '.join(rest)}: {outcome(v, seen)}")
        was = [plan(v, i | {"sure": True}) for i in v["intents"]]
        if "to" in said: next(a for a in v["actors"] if a["id"] == v["choices"]["actor"])["at"] = said["to"]
        for i in seen["intents"]:
            if plan(v, i | {"sure": True}) not in was: print(f"  then plan {plan(v, i)}")
    elif do == "tries":
        v = p.read("battle")
        for s in v["choices"]["skills"] if v["choices"] else []:
            for t in s["targets"] if s["ready"] else []:
                print(f"  {s['id'].split('.')[-1]} {at(t)}: {outcome(v, p.preview('battle.act', do='skill', skill=s['id'], at=t))}")
    elif do == "auto":
        # Whoever acts decides for themselves: for a turn, or to the end.
        while True:
            r = p.send("battle.act", do="auto")
            if rest != ["all"] or r["view"]["result"]: break
        told(r["view"], r["events"]); field(r["view"])
    elif do in ("go", "back", "use", "hold", "end", "flee", "down"):
        r = p.send("battle.act", **order(p.read("battle"), words)); v = r["view"]
        told(v, r["events"])
        if do in ("hold", "end", "flee", "down") or v["result"]: field(v)
        return {"round": v["round"], "result": v["result"], "hp": {a["id"]: a["hp"]["now"] for a in v["actors"]}, "events": r["events"]}
    elif do == "leave":
        if p.read("battle")["result"] is None and rest != ["now"]: raise Refused("the fight still runs: `leave now` walks off with what has been won, `flee` takes one of yours over the rim")
        where = p.send("battle.leave")["place"]; b = p.read("burden")
        if last(p): return
        mourn(p, p.read("wounds")); stepped(p, p.read("companies"))
        if where != "drop": brought(b["last"])
        outside(p, p.read("map")) if where == "map" else road(p.read("road")) if where == "road" else page(p, where if where in ("drop", "compendium") else "camp")
        if where in ("map", "compendium"): backs(b)
    elif do == "pick":
        i = p.read("drop")["items"][int(rest[0]) - 1]["item"]; p.send("drop.take", item=i["id"])
        if rest[1:]: p.send("gear.wear", item=i["id"])
        page(p, "camp"); return {"item": i["name"], "worn": bool(rest[1:])}
    elif do == "wear": p.send("gear.wear", item=p.read("hero")["bag"][int(rest[0]) - 1]["id"]); page(p, "hero")
    elif do == "remove": p.send("gear.remove", slot=rest[0].capitalize()); page(p, "hero")
    elif do == "raise":
        a, by = find(p.read("hero")["attributes"], rest[0], "id")["id"], int(rest[1]) if rest[1:] else 1
        print(changes(p.preview("attribute.raise", attribute=a, by=by))); p.send("attribute.raise", attribute=a, by=by)
    elif do == "spend": print(changes(p.preview("attribute.spend", way=rest[0]))); p.send("attribute.spend", way=rest[0])
    elif do == "carry": p.send("skills.carry", skills=[find(p.read("hero")["skills"], w, "id", "name")["id"] for w in rest]); page(p, "hero")
    elif do == "reset": p.send("attribute.reset"); page(p, "hero")
    elif do == "node":
        n = find(p.read("tree")["nodes"], " ".join(rest), "id", "name")["id"]
        print(changes(p.preview("tree.open", node=n))); p.send("tree.open", node=n)
    elif do == "builds": page(p, "builds")
    elif do in ("keep", "put", "drop"): p.send({"keep": "build.keep", "put": "build.wear", "drop": "build.drop"}[do], name=" ".join(rest), who=p.who or "hero"); page(p, "builds")
    elif do == "school":
        if rest[0] == "none": p.send("school.end")
        else: p.send("school.teach", who="hero" if rest[0] == "hero" else find(p.read("people"), " ".join(rest), "id", "name")["id"])
        page(p, "camp")
    elif do == "forget": p.send("tree.reset"); page(p, "tree")
    else: raise Refused(f"no command '{do}'; see --help")


def main():
    args = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    args.add_argument("--url", default=os.environ.get("KEEPVERSE_URL", "http://127.0.0.1:5090"))
    args.add_argument("--as", dest="name", default="me", help="keeps several players apart")
    args.add_argument("--log", help=f"default {HOME}-NAME.log")
    args.add_argument("words", nargs=argparse.REMAINDER)
    a = args.parse_args()
    p, line = Player(a.url, a.name), []
    lines = []
    for w in a.words + [","]:
        if w != ",": line.append(w)
        elif line: lines.append(line); line = []
    if not lines: args.print_help()
    with open(a.log or f"{HOME}-{a.name}.log", "a") as log:
        for words in lines:
            print(f"> {' '.join(words)}")
            entry = {"save": p.save, "do": " ".join(words)}
            try: entry |= act(p, words) or {}
            except (Refused, IndexError, ValueError) as e:
                if not isinstance(e, Refused): e = f"'{' '.join(words)}' lacks something or names what is not there; see --help"
                print(f"  refused: {e}"); log.write(json.dumps(entry | {"refused": str(e)}) + "\n"); sys.exit(1)
            log.write(json.dumps(entry) + "\n")


main()
