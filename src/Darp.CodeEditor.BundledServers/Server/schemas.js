// How the JSON and YAML servers load schemas: those that the app registered with their text, and local files by their
// path. Nothing loads from a network, neither the web nor a share, whose path a document could name.
import { URI } from "vscode-uri";

/**
 * The base URI of each schema read so far, from its root $id, by the URI it was read from: references in it resolve
 * against it. Each read of a schema sets its base anew, also after its $id was removed.
 */
const bases = new Map();

/**
 * The service that reads a schema by its URI.
 * @param registrations the schemas from the server's initialization options: { uri, content? }. Those without
 * content are files.
 */
export function schemaRequestService(registrations) {
    const contents = new Map();
    for (const { uri, content } of registrations) {
        if (content !== undefined) {
            contents.set(URI.parse(uri).toString(), content);
        }
    }
    return async uri => {
        const parsed = tryParse(uri);
        const content = contents.get(parsed?.toString()) ?? readLocalFile(parsed, uri);
        rememberBase(parsed.toString(), content);
        return content;
    };
}

/** The parsed URI; undefined for a file URI whose path starts with two slashes, such as file:////server/share. */
function tryParse(uri) {
    try {
        return URI.parse(uri);
    } catch {
        return undefined;
    }
}

function readLocalFile(parsed, uri) {
    if (!/^file:/i.test(uri)) {
        throw new Error(`The app registered no schema '${uri}', and only files load by their URI.`);
    }
    // A host, or a path that starts with two slashes either way, as \\server\share, \\?\UNC\server\share and
    // file:////server/share have, is a share on the network.
    if (parsed === undefined || parsed.authority !== "" || /^[\\/]{2}/.test(parsed.fsPath)) {
        throw new Error(`Schemas on a network share don't load: '${uri}'.`);
    }
    return host.readFile(parsed.fsPath);
}

function rememberBase(uri, content) {
    let id;
    try {
        const schema = JSON.parse(content);
        id = schema?.$id ?? schema?.id;
    } catch {
        // Not JSON: the schema has no $id.
    }
    const base = typeof id === "string" ? resolveReference(uri, id.split("#")[0]) : uri;
    if (base === uri) {
        bases.delete(uri);
    } else {
        bases.set(uri, base);
    }
}

/**
 * Resolves a reference, such as a $ref or a $id, as a URI reference against the URI of the schema or document that has
 * it: for a server that applies a schema's $id itself, as yaml-language-server does.
 */
export const workspaceContext = {
    resolveRelativePath: (reference, resource) => resolveReference(resource, reference),
};

/**
 * As workspaceContext, but against a schema's root $id where it has one: for a server that doesn't apply $id itself, as
 * VS Code's JSON language service doesn't. A server that does would apply it twice.
 */
export const workspaceContextWithIds = {
    resolveRelativePath: (reference, resource) =>
        resolveReference(bases.get(tryParse(resource)?.toString()) ?? resource, reference),
};

/** A URI's parts, as RFC 3986's appendix B splits them: scheme, authority, path, query and fragment. */
const uriParts = /^(?:([^:/?#]+):)?(?:\/\/([^/?#]*))?([^?#]*)(?:\?([^#]*))?(?:#(.*))?$/s;

/** The target URI of a reference against a base URI, as RFC 3986's section 5.2 resolves it. */
function resolveReference(base, reference) {
    const [, scheme, authority, path, query, fragment] = uriParts.exec(reference);
    const [, baseScheme, baseAuthority, basePath, baseQuery] = uriParts.exec(base);
    const target =
        scheme !== undefined ? { scheme, authority, path: removeDotSegments(path), query }
        : authority !== undefined ? { scheme: baseScheme, authority, path: removeDotSegments(path), query }
        : path === "" ? { scheme: baseScheme, authority: baseAuthority, path: basePath, query: query ?? baseQuery }
        : {
              scheme: baseScheme,
              authority: baseAuthority,
              path: removeDotSegments(path.startsWith("/") ? path : merge(baseAuthority, basePath, path)),
              query,
          };
    return (
        (target.scheme !== undefined ? `${target.scheme}:` : "")
        + (target.authority !== undefined ? `//${target.authority}` : "")
        + target.path
        + (target.query !== undefined ? `?${target.query}` : "")
        + (fragment !== undefined ? `#${fragment}` : "")
    );
}

/** A relative path after the folder of the base's path. */
function merge(baseAuthority, basePath, path) {
    return baseAuthority !== undefined && basePath === "" ? `/${path}` : basePath.slice(0, basePath.lastIndexOf("/") + 1) + path;
}

/** The path without its . and .. segments. */
function removeDotSegments(path) {
    const segments = path.split("/");
    const output = [];
    segments.forEach((segment, index) => {
        const last = index === segments.length - 1;
        if (segment === "." || segment === "..") {
            if (segment === ".." && output.length > (output[0] === "" ? 1 : 0)) {
                output.pop();
            }
            if (last) {
                output.push("");
            }
        } else {
            output.push(segment);
        }
    });
    return output.join("/");
}
