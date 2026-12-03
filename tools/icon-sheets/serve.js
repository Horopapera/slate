// Tiny static server for the icon preview page (supports range requests so video can seek).
// POST /save?name=star  stores the request body as <out>/star.png, where <out> is the folder given as the first argument.
const http = require("http"), fs = require("fs"), path = require("path");
const out = process.argv[2] || path.join(__dirname, "sheets");
const types = { ".html": "text/html", ".png": "image/png", ".mp4": "video/mp4", ".js": "text/javascript" };
http.createServer((req, res) => {
  const url = new URL(req.url, "http://localhost");
  if (req.method === "POST" && url.pathname === "/save") {
    const name = url.searchParams.get("name") || "";
    if (!/^[a-z]{2,12}$/.test(name)) { res.writeHead(400); res.end("bad name"); return; }
    const parts = [];
    req.on("data", c => parts.push(c));
    req.on("end", () => {
      const body = Buffer.concat(parts);
      if (body.length < 8 || body.readUInt32BE(0) !== 0x89504e47) { res.writeHead(400); res.end("not a png"); return; }
      fs.mkdirSync(out, { recursive: true });
      fs.writeFileSync(path.join(out, name + ".png"), body);
      res.writeHead(200); res.end("saved " + body.length);
    });
    return;
  }
  const name = path.basename(decodeURIComponent(url.pathname)) || "preview.html";
  const file = path.join(__dirname, name);
  if (!fs.existsSync(file)) { res.writeHead(404); res.end("not found"); return; }
  const size = fs.statSync(file).size, type = types[path.extname(file)] || "application/octet-stream";
  const m = /bytes=(\d+)-(\d*)/.exec(req.headers.range || "");
  if (m) {
    const start = +m[1], end = m[2] ? +m[2] : size - 1;
    res.writeHead(206, { "Content-Type": type, "Content-Range": "bytes " + start + "-" + end + "/" + size, "Accept-Ranges": "bytes", "Content-Length": end - start + 1 });
    fs.createReadStream(file, { start, end }).pipe(res);
  } else {
    res.writeHead(200, { "Content-Type": type, "Content-Length": size, "Accept-Ranges": "bytes", "Cache-Control": "no-store" });
    fs.createReadStream(file).pipe(res);
  }
}).listen(8791, "127.0.0.1", () => console.log("serving on http://127.0.0.1:8791, saving sheets to " + out));
