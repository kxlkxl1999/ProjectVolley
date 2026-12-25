import json
import tempfile
import threading
import unittest
import urllib.request
from pathlib import Path

import review


class ReviewFlow(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        srv = self.srv = review.serve(self.root, 0)
        self.addCleanup(srv.server_close)
        self.addCleanup(srv.shutdown)
        thread = threading.Thread(target=srv.serve_forever, daemon=True)
        thread.start()
        self.base = 'http://' + srv.host

    def request(self, path, record=None, **extra):
        headers = {"Origin": self.base, "X-Review": self.srv.token, **extra}
        req = urllib.request.Request(self.base+path, data=review.encoded(record) if record else None,
                                     headers=headers)
        return urllib.request.build_opener(urllib.request.ProxyHandler({})).open(req, timeout=6)

    def test_scope(self):
        key = next(k for k, row in self.srv.index.items() if row.get("available") and len(row["skills"])>1)
        clip = self.srv.index[key]
        other = clip["skills"][1] + "|" + clip["id"]
        with self.request("/media/"+clip["file"], Range="bytes=4-7") as f:
            self.assertEqual((f.status, f.read()), (206, b"ftyp"))
        self.assertFalse(self.root.joinpath("marks.jsonl").exists())
        sample = dict(key=key, label="good", note="仅看脚步", tags=["脚步"], cue=clip["cue"]+.1)
        for path, row, extra, expected in [
                ("/api/mark", sample, {"Origin":"https://example.invalid"}, 403),
                ("/api/mark", {**sample,"key":"unknown"}, {}, 400),
                ("/media/../review.py", None, {}, 404)]:
            with self.assertRaises(urllib.error.HTTPError) as ctx:
                self.request(path, row, **extra)
            self.assertEqual(ctx.exception.code, expected)
        with self.request("/api/mark", sample) as f:
            first = json.load(f)
            self.assertEqual(first["markedSourceTime"],round(clip["at"]+.1,4))
            self.assertEqual(first["mediaHash"],clip["mediaHash"])
        for label in ("maybe", "no"):
            with self.request("/api/mark", {**sample,"key":other,"label":label}) as f:
                self.assertEqual(f.status,200)
        with self.request("/api/catalog") as f:
            db=json.load(f)
            self.assertEqual(len(db["skills"]),41)
            self.assertEqual(db["labels"][key]["note"],"仅看脚步")
            self.assertEqual(db["labels"][other]["label"],"no")
        self.assertEqual(len((self.root/"marks.jsonl").read_bytes().splitlines()),3)
        self.assertEqual(review.selected(self.root, self.srv.index), [first])
        with self.request("/api/mark", {**sample,"label":""}) as f:
            self.assertEqual(f.status,200)
        self.assertEqual(review.history(self.root)[key]["label"],"")
        self.assertEqual(review.selected(self.root,self.srv.index),[])


if __name__ == '__main__':
    unittest.main()
