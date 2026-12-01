// How the JSON and YAML servers keep their documents' parses and publish their diagnostics.

/** How long a server waits after a document's last change before it checks it, as VS Code's servers do. */
const validationDelay = 300;

/** Caches what parse returns for a document until its next version. */
export function cacheByVersion(parse) {
    const cache = new WeakMap();
    return document => {
        let entry = cache.get(document);
        if (entry?.version !== document.version) {
            entry = { version: document.version, value: parse(document) };
            cache.set(document, entry);
        }
        return entry.value;
    };
}

/**
 * Checks each open document a moment after its last change, and publishes the diagnostics of the version it checked
 * as publishChecked does. Closing a document clears its diagnostics.
 * @returns a function that checks every open document again.
 */
export function publishDiagnostics(connection, documents, check) {
    const pending = new Map();
    const schedule = document => {
        clearTimeout(pending.get(document.uri));
        pending.set(
            document.uri,
            setTimeout(() => {
                pending.delete(document.uri);
                publishChecked(connection, documents, document, check);
            }, validationDelay)
        );
    };
    documents.onDidChangeContent(({ document }) => schedule(document));
    documents.onDidClose(({ document }) => {
        clearTimeout(pending.get(document.uri));
        pending.delete(document.uri);
        connection.sendDiagnostics({ uri: document.uri, diagnostics: [] });
    });
    return () => documents.all().forEach(schedule);
}

/**
 * Checks a document and publishes the diagnostics of the version it checked, unless a newer version arrived meanwhile
 * or the document was closed, also when it was opened again: clients open a document again with the same version.
 */
export async function publishChecked(connection, documents, document, check) {
    const { uri, version } = document;
    const diagnostics = await check(document);
    if (documents.get(uri) === document && document.version === version) {
        await connection.sendDiagnostics({ uri, version, diagnostics });
    }
}
