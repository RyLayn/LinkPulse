"""Genera data/catalog.json.gz (catálogo inicial) desde el buscador público de Nintendo Europa.

Uso:  python tools/build_catalog.py [respuesta_guardada.json]
Solo guarda datos fácticos y enlaces; las descripciones se consultan bajo demanda en la aplicación.
"""
import datetime, gzip, json, pathlib, sys, urllib.parse, urllib.request

URL = "https://searching.nintendo-europe.com/es/select"
FIELDS = ("fs_id,title,url,publisher,playable_on_txt,image_url_sq_s,image_url_h2x1_s,"
          "image_url_h16x9_s,dates_released_dts")

def fetch():
    docs, start = [], 0
    while True:
        q = urllib.parse.urlencode({"q": "*", "fq": "type:GAME AND system_type:nintendoswitch*", "fl": FIELDS,
                                    "sort": "fs_id asc", "rows": 5000, "start": start, "wt": "json"})
        with urllib.request.urlopen(f"{URL}?{q}", timeout=120) as r:
            page = json.load(r)["response"]
        docs += page["docs"]
        start += 5000
        if start >= page["numFound"]:
            return docs

def main():
    docs = (json.load(open(sys.argv[1], encoding="utf-8"))["response"]["docs"] if len(sys.argv) > 1 else fetch())
    games = []
    for d in docs:
        title = " ".join((d.get("title") or "").split())
        if not title:
            continue
        covers = [d.get(k) for k in ("image_url_sq_s", "image_url_h2x1_s", "image_url_h16x9_s")]
        covers = [c.replace(" ", "%20") for c in covers if c and c.startswith("https://")]
        games.append({"i": d["fs_id"], "t": title, "p": 2 if "BEE" in d.get("playable_on_txt", []) else 1,
                      "c": covers[0] if covers else None, "a": covers[1] if len(covers) > 1 else None,
                      "b": d.get("publisher"), "r": (d.get("dates_released_dts") or [""])[0][:10] or None,
                      "u": d.get("url")})
    out = pathlib.Path(__file__).resolve().parent.parent / "data" / "catalog.json.gz"
    payload = {"version": datetime.date.today().isoformat(), "source": URL, "games": games}
    out.write_bytes(gzip.compress(json.dumps(payload, ensure_ascii=False, separators=(",", ":")).encode(), 9))
    print(len(games), "juegos;", sum(g["p"] == 2 for g in games), "de Switch 2;", out.stat().st_size, "bytes")

if __name__ == "__main__":
    main()
