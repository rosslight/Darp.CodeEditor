// The YAML server matches its file patterns, such as **/settings.yaml, against the whole path. Without dot, picomatch
// skips the folders whose names start with a dot, such as ~/.config; the JSON server's patterns match there too.
import picomatch from "../../Darp.CodeEditor.BundledServers/Server/node_modules/picomatch/index.js";

export default (patterns, options) => picomatch(patterns, { ...options, dot: true });
