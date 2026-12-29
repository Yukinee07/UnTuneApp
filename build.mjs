// Puts the apps together in dist/. The sound engine, the look and the models live once, in shared/.
//   node build.mjs            extension and web app
//   node build.mjs site       the page with all four apps, with the web app in it (downloads: put them in dist/site/download)
//   node build.mjs extension  one of them ("android" fills android/www with the web app)
import fs from "fs"; import path from "path";
const here = path.dirname(new URL(import.meta.url).pathname.replace(/^\/([A-Za-z]:)/, "$1"));
for (const app of process.argv.length > 2 ? process.argv.slice(2) : ["extension", "web"]) {
  const out = app === "android" ? path.join(here, "android/www") : path.join(here, "dist", app);
  fs.rmSync(out, { recursive: true, force: true });
  if (app === "site") {
    const from = path.join(here, "site"), skip = ["node_modules", "src", "tools", "package.json", "package-lock.json"];
    fs.cpSync(from, out, { recursive: true, filter: (f) => !skip.includes(path.relative(from, f).split(path.sep)[0]) });
    // three.js and the scene in one file ("npm install" in site/ once)
    const { build } = await import(new URL("./site/node_modules/esbuild/lib/main.js", import.meta.url));
    await build({ entryPoints: [path.join(from, "src/scene.js")], outfile: path.join(out, "scene.js"), bundle: true, minify: true, format: "esm", target: "es2022", legalComments: "none", banner: { js: "/* UnTune scene. Contains three.js, MIT License, Copyright 2010-2025 three.js authors */" } });
    for (const f of ["theme.css", "untune-bars.js", "grain.png", "fonts"]) fs.cpSync(path.join(here, "shared", f), path.join(out, f), { recursive: true });
    for (const part of ["shared", "web"]) fs.cpSync(path.join(here, part), path.join(out, "app"), { recursive: true });
    for (const f of ["README.md", "serve_app.py"]) fs.rmSync(path.join(out, "app", f), { force: true });
    continue;
  }
  fs.cpSync(path.join(here, "shared"), out, { recursive: true });
  fs.cpSync(path.join(here, app === "android" ? "web" : app), out, { recursive: true });
  let size = 0;
  for (const f of fs.readdirSync(out, { recursive: true, withFileTypes: true })) if (f.isFile()) size += fs.statSync(path.join(f.parentPath || f.path, f.name)).size;
  console.log(`${path.relative(here, out)}: ${(size / 1e6).toFixed(1)} MB`);
}
