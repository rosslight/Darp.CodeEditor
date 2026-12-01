// A language server of the tests' own whose checks wait for the client: it asks the client for each document's
// diagnostics, so that a test decides when a check ends. It publishes them as the JSON and YAML servers do.
import { TextDocument } from "vscode-json-languageservice";
import { TextDocuments, TextDocumentSyncKind } from "vscode-languageserver";
import { createHostConnection } from "../../../src/Darp.CodeEditor.BundledServers/Server/connection.js";
import { publishDiagnostics } from "../../../src/Darp.CodeEditor.BundledServers/Server/documents.js";

const connection = createHostConnection();
const documents = new TextDocuments(TextDocument);

connection.onInitialize(() => ({ capabilities: { textDocumentSync: TextDocumentSyncKind.Full } }));

publishDiagnostics(connection, documents, document =>
    connection.sendRequest("test/check", { uri: document.uri, text: document.getText() })
);

// Answered once the server has handled every message before it, and sent what they made it send.
connection.onRequest("test/flush", () => null);

documents.listen(connection);
connection.listen();
