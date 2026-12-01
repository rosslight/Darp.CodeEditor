// The JSON language server: VS Code's JSON language service, with the app's schemas from the initialization options.
import { getLanguageService, TextDocument } from "vscode-json-languageservice";
import { TextDocuments, TextDocumentSyncKind } from "vscode-languageserver";
import { createHostConnection } from "../../Darp.CodeEditor.BundledServers/Server/connection.js";
import { cacheByVersion, publishDiagnostics } from "../../Darp.CodeEditor.BundledServers/Server/documents.js";
import { schemaRequestService, workspaceContextWithIds } from "../../Darp.CodeEditor.BundledServers/Server/schemas.js";

const connection = createHostConnection();
const documents = new TextDocuments(TextDocument);
let service;
let schemas = [];
const parse = cacheByVersion(document => service.parseJSONDocument(document));

// As VS Code: JSON with comments allows them and warns for trailing commas, and JSON allows neither.
const isJsonc = document => document.languageId === "jsonc";

/** Registers the schemas, which also forgets every schema loaded so far. */
const configure = () =>
    service.configure({ validate: true, schemas: schemas.map(({ uri, fileMatch }) => ({ uri, fileMatch })) });

connection.onInitialize(({ initializationOptions, capabilities }) => {
    schemas = initializationOptions?.schemas ?? [];
    service = getLanguageService({
        clientCapabilities: capabilities,
        schemaRequestService: schemaRequestService(schemas),
        workspaceContext: workspaceContextWithIds,
    });
    configure();
    return {
        capabilities: {
            textDocumentSync: { openClose: true, change: TextDocumentSyncKind.Incremental },
            completionProvider: { triggerCharacters: ['"', ":"] },
            hoverProvider: true,
        },
    };
});

const validateAll = publishDiagnostics(connection, documents, async document =>
    document.getText().length === 0
        ? []
        : service.doValidation(
              document,
              parse(document),
              isJsonc(document)
                  ? { comments: "ignore", trailingCommas: "warning" }
                  : { comments: "error", trailingCommas: "error" }
          )
);

// The app changed a schema file: read the schemas again, and check the documents with them.
connection.onDidChangeConfiguration(() => {
    configure();
    validateAll();
});

connection.onCompletion(({ textDocument, position }) => {
    const document = documents.get(textDocument.uri);
    return document ? service.doComplete(document, position, parse(document)) : null;
});

connection.onHover(({ textDocument, position }) => {
    const document = documents.get(textDocument.uri);
    return document ? service.doHover(document, position, parse(document)) : null;
});

documents.listen(connection);
connection.listen();
