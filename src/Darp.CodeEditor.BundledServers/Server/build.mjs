// Bundles a language server for the QuickJS host: node build.mjs <server folder> <output folder>
//
// The server folder has server.js, and bundle.mjs, whose default export names the bundle (title), adds esbuild
// options and adds notices for content that comes without a license file. The output folder gets server.js, a classic
// script, and THIRD-PARTY-NOTICES.txt with the licenses of the npm packages in it.
import { build } from "esbuild";
import { readdirSync, readFileSync, writeFileSync } from "node:fs";
import { dirname, join, resolve } from "node:path";
import { fileURLToPath, pathToFileURL } from "node:url";

const here = dirname(fileURLToPath(import.meta.url));

/** The license of a package without a license file, such as @vscode/l10n, with its author. */
const mit = `MIT License

Copyright (c) <holder>

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.`;

if (process.argv.length !== 4) {
    console.error("Usage: node build.mjs <server folder> <output folder>");
    process.exit(2);
}
const [serverFolder, outputFolder] = process.argv.slice(2).map(folder => resolve(folder));
const { title, notices = "", ...options } = (await import(pathToFileURL(join(serverFolder, "bundle.mjs")))).default;

const { metafile } = await build({
    entryPoints: [join(serverFolder, "server.js")],
    outfile: join(outputFolder, "server.js"),
    bundle: true,
    platform: "browser",
    format: "iife",
    target: "es2022",
    minify: true,
    legalComments: "none",
    metafile: true,
    logLevel: "warning",
    // The servers' imports resolve to this folder's npm packages, and so do aliases.
    absWorkingDir: here,
    nodePaths: [join(here, "node_modules")],
    ...options,
});

// The packages whose files are in the bundle: the folder after the last node_modules of each input.
const packages = new Map();
for (const input of Object.keys(metafile.inputs)) {
    const folder = /^(.*node_modules\/(?:@[^/]+\/)?[^/]+)\//.exec(input.replaceAll("\\", "/"))?.[1];
    if (folder) {
        const { name, version, license, author } = JSON.parse(readFileSync(join(here, folder, "package.json"), "utf8"));
        packages.set(`${name}@${version}`, { name, version, license, author, folder: join(here, folder) });
    }
}

const sections = [...packages.values()]
    .sort((a, b) => a.name.localeCompare(b.name))
    .map(({ name, version, license, author, folder }) => {
        const heading = `${name} ${version} (${license})`;
        return `${heading}\n${"-".repeat(heading.length)}\n\n${licenseText(name, license, author, folder)}`;
    });
writeFileSync(
    join(outputFolder, "THIRD-PARTY-NOTICES.txt"),
    [
        `Third-party notices for ${title}`,
        "server.js bundles the npm packages below. Their licenses follow.",
        ...sections,
        ...(notices ? [notices.trim()] : []),
    ].join("\n\n\n") + "\n"
);

function licenseText(name, license, author, folder) {
    const file = readdirSync(folder).find(file => /^(licen[cs]e|copying)(\.(md|txt))?$/i.test(file));
    if (file) {
        return readFileSync(join(folder, file), "utf8").replaceAll("\r\n", "\n").trim();
    }
    if (license === "MIT" && author) {
        const holder = typeof author === "string" ? author : author.name;
        return mit.replace("<holder>", holder);
    }
    throw new Error(`${name} has no license file: add its notice to bundle.mjs.`);
}
