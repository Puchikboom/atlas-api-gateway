from http.server import BaseHTTPRequestHandler, HTTPServer
class Catalog(BaseHTTPRequestHandler):
    def do_GET(self):
        if self.path!="/catalog":
            self.send_error(404)
            return
        self.send_response(200)
        self.send_header("Content-Type","application/json")
        self.end_headers()
        self.wfile.write(b'{"items":[{"id":1,"name":"Synthetic item"}]}')
if __name__=="__main__":
    HTTPServer(("127.0.0.1",5091),Catalog).serve_forever()
