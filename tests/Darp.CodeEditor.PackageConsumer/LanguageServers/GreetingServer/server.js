// A language server of the app's own, on the host interface alone: it greets each document that opens with a
// diagnostic that has the greeting from the initialization options.
let greeting;

const send = message => host.send(JSON.stringify({ jsonrpc: "2.0", ...message }));

host.onmessage = text => {
    const { id, method, params } = JSON.parse(text);
    if (method === "initialize") {
        greeting = params.initializationOptions.greeting;
        send({ id, result: { capabilities: { textDocumentSync: 1 } } });
    } else if (method === "textDocument/didOpen") {
        const start = { line: 0, character: 0 };
        const diagnostic = { range: { start, end: start }, message: greeting };
        send({
            method: "textDocument/publishDiagnostics",
            params: { uri: params.textDocument.uri, diagnostics: [diagnostic] },
        });
    } else if (method === "exit") {
        host.exit(0);
    } else if (id !== undefined && method !== undefined) {
        send({ id, result: null });
    }
};
