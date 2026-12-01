// A language server of the tests' own, as an app writes one: hovers greet with the greeting from the initialization
// options, and each TODO is a warning.
import { DiagnosticSeverity, TextDocumentSyncKind } from "vscode-languageserver";
import { createHostConnection } from "../../../src/Darp.CodeEditor.BundledServers/Server/connection.js";

const connection = createHostConnection();
let greeting;

connection.onInitialize(({ initializationOptions }) => {
    greeting = initializationOptions.greeting;
    return { capabilities: { textDocumentSync: TextDocumentSyncKind.Full, hoverProvider: true } };
});

connection.onHover(() => ({ contents: greeting }));

const check = ({ uri, version, text }) =>
    connection.sendDiagnostics({
        uri,
        version,
        diagnostics: [...text.matchAll(/TODO/g)].map(({ index }) => ({
            range: { start: at(text, index), end: at(text, index + 4) },
            severity: DiagnosticSeverity.Warning,
            message: "Still to do.",
        })),
    });

connection.onDidOpenTextDocument(({ textDocument }) => check(textDocument));
connection.onDidChangeTextDocument(({ textDocument, contentChanges }) =>
    check({ ...textDocument, text: contentChanges.at(-1).text })
);

/** The protocol's position of an offset in the text. */
function at(text, offset) {
    const lines = text.slice(0, offset).split("\n");
    return { line: lines.length - 1, character: lines.at(-1).length };
}

connection.listen();
