// How build.mjs bundles the YAML server. Paths are relative to the folder of build.mjs.
import { readFileSync } from "node:fs";
import { fileURLToPath } from "node:url";

const packageJson = new URL(
    "../../Darp.CodeEditor.BundledServers/Server/node_modules/yaml-language-server/package.json",
    import.meta.url
);
const { version } = JSON.parse(readFileSync(packageJson, "utf8"));

export default {
    title: "the YAML language server of Darp.CodeEditor.Yaml",
    alias: {
        path: "path-browserify",
        picomatch: "../../Darp.CodeEditor.Yaml/Server/picomatch.js",
        // The connection's glue uses the protocol modules of yaml-language-server's handlers, whose version it needs.
        "vscode-languageserver": "./node_modules/yaml-language-server/node_modules/vscode-languageserver/lib/common/api.js",
    },
    define: { "process.env.YAML_LANGUAGE_SERVER_VERSION": JSON.stringify(version) },
    plugins: [
        {
            name: "no-formatter",
            setup(build) {
                const stub = fileURLToPath(new URL("no-formatter.js", import.meta.url));
                build.onResolve({ filter: /^prettier(\/|$)/ }, () => ({ path: stub }));
            },
        },
    ],
};
