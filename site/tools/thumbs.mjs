// Pictures of the four apps for "Get UnTune": node site/tools/thumbs.mjs  (needs npm install in site/, Chrome, and playwright: PLAYWRIGHT=<folder>)
import fs from "fs"; import path from "path"; import http from "http"; import { createRequire } from "module"; import { pathToFileURL, fileURLToPath } from "url";
const here = path.dirname(fileURLToPath(import.meta.url)), modules = path.join(here, "../node_modules"), { build } = await import(pathToFileURL(path.join(modules, "esbuild/lib/main.js")));
const js = (await build({ entryPoints: [path.join(here, "thumbs.js")], bundle: true, format: "iife", write: false, nodePaths: [modules] })).outputFiles[0].text, { chromium } = createRequire(import.meta.url)(process.env.PLAYWRIGHT || "playwright");
const s = http.createServer((q, r) => { r.setHeader("content-type", "text/html"); r.end(`<body style="margin:0"><script>${js.replace(/<\/script/g, "<\\/script")}</script>`); }).listen(8172, "127.0.0.1");
const b = await chromium.launch({ channel: "chrome", headless: true, args: ["--use-angle=d3d11", "--ignore-gpu-blocklist", "--enable-gpu"] }), p = await b.newPage(); p.on("pageerror", (e) => console.log(e.message));
fs.mkdirSync(path.join(here, "../apps"), { recursive: true });
for (const [i, name] of ["windows", "extension", "android", "web"].entries()) for (const light of ["", "light"]) {
  await p.goto(`http://127.0.0.1:8172/?shape=${i}${light && "&light"}`); await p.waitForFunction(() => document.title === "done", null, { timeout: 60000 });
  const data = await p.evaluate(() => { const c = document.querySelector("canvas"), o = document.createElement("canvas"); o.width = 480; o.height = 380; const g = o.getContext("2d"); g.imageSmoothingQuality = "high"; g.drawImage(c, 0, 0, 480, 380); return o.toDataURL("image/webp", 0.86); });
  fs.writeFileSync(path.join(here, `../apps/${name}${light && "-light"}.webp`), Buffer.from(data.split(",")[1], "base64"));
}
await b.close(); s.close();
