// Takes the pictures of the logo: node logo/render.mjs  (needs "npm install" in site/, Chrome, and playwright: PLAYWRIGHT=<folder>)
import fs from "fs"; import path from "path"; import http from "http"; import { createRequire } from "module"; import { pathToFileURL, fileURLToPath } from "url";
const here = path.dirname(fileURLToPath(import.meta.url)), { build } = await import(pathToFileURL(path.join(here, "../site/node_modules/esbuild/lib/main.js")));
const js = (await build({ entryPoints: [path.join(here, "scene.js")], bundle: true, format: "iife", write: false, nodePaths: [path.join(here, "../site/node_modules")] })).outputFiles[0].text;
const { chromium } = createRequire(import.meta.url)(process.env.PLAYWRIGHT || "playwright");
const s = http.createServer((q, r) => { r.setHeader("content-type", "text/html"); r.end(q.url.includes("svg=") ? fs.readFileSync(path.join(here, new URL(q.url, "http://x").searchParams.get("svg"))) : `<body style="margin:0"><script>${js.replace(/<\/script/g, "<\\/script")}</script>`); }).listen(8171, "127.0.0.1");
const b = await chromium.launch({ channel: "chrome", headless: true, args: ["--use-angle=d3d11", "--ignore-gpu-blocklist", "--enable-gpu"] }), p = await b.newPage({ viewport: { width: 600, height: 600 } }); p.on("pageerror", (e) => console.log(e.message));
for (const [q, name] of [["", "icon"], ["?bare", "mark"]]) { await p.goto("http://127.0.0.1:8171/" + q); await p.waitForFunction(() => document.title === "done"); fs.writeFileSync(path.join(here, name + "_large.png"), Buffer.from((await p.evaluate(() => document.querySelector("canvas").toDataURL("image/png"))).split(",")[1], "base64")); }
// the flat one, for small sizes
const svg = fs.readFileSync(path.join(here, "untune.svg"), "utf8"); await p.setContent(`<body style="margin:0;background:transparent"><div style="width:512px;height:512px">${svg}</div>`); await p.screenshot({ path: path.join(here, "flat_large.png"), clip: { x: 0, y: 0, width: 512, height: 512 }, omitBackground: true });
await b.close(); s.close();
