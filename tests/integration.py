import json
import time
from concurrent.futures import ThreadPoolExecutor
from urllib.request import urlopen
from urllib.error import HTTPError
import unittest

BASE="http://127.0.0.1:5090"
def get(path):
    try:
        with urlopen(BASE+path,timeout=6) as r:return r.status,r.headers,json.loads(r.read())
    except HTTPError as e:return e.code,e.headers,None

class GatewayTests(unittest.TestCase):
    def test_burst_global_limit_and_reset(self):
        self.assertEqual(get("/not-a-route")[0],404)
        with ThreadPoolExecutor(max_workers=10) as pool:
            responses=list(pool.map(lambda _:get("/api/catalog"),range(10)))
        self.assertEqual(sorted(r[0] for r in responses),[200]*5+[429]*5)
        for status,headers,data in responses:
            if status==200:self.assertEqual(data["items"][0]["id"],1)
            else:self.assertGreater(int(headers["Retry-After"]),0)
        time.sleep(10.5)
        self.assertEqual(get("/api/catalog")[0],200)
if __name__=="__main__":unittest.main()
