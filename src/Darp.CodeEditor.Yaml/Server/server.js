// The YAML language server: yaml-language-server as its browser build starts it, with the app's schemas and their
// associations from the initialization options.
import { DiagnosticSeverity } from "vscode-languageserver";
import { YAMLServerInit } from "yaml-language-server/out/src/yamlServerInit.js";
import { SettingsState } from "yaml-language-server/out/src/yamlSettings.js";
import { TelemetryImpl } from "yaml-language-server/out/src/languageserver/telemetry.js";
import { yamlDocumentsCache } from "yaml-language-server/out/src/languageservice/parser/yaml-documents.js";
import { YAMLSchemaService } from "yaml-language-server/out/src/languageservice/services/yamlSchemaService.js";
import { removeDuplicatesObj } from "yaml-language-server/out/src/languageservice/utils/arrUtils.js";
import { createHostConnection } from "../../Darp.CodeEditor.BundledServers/Server/connection.js";
import { publishChecked } from "../../Darp.CodeEditor.BundledServers/Server/documents.js";
import { schemaRequestService, workspaceContext } from "../../Darp.CodeEditor.BundledServers/Server/schemas.js";

const connection = createHostConnection();
const settings = new SettingsState();
// The host has no network: the catalogs of schemas on the web stay off.
settings.schemaStoreEnabled = false;
settings.kubernetesCRDStoreEnabled = false;
// As the JSON server and VS Code's servers wait after a document's last change before they check it.
settings.validationDelayMs = 300;

// A schema that a document names, in a comment or with $schema, resolves against the document's URI as references in
// schemas do. The server's own resolves file paths with the browser's path module, which knows no drive letters.
YAMLSchemaService.prototype.resolveSchemaRef = (resource, reference) =>
    workspaceContext.resolveRelativePath(reference, resource);

// The server keeps a document's parse by its URI and version, and clients open a document again with the same version.
settings.documents.onDidClose(({ document }) => yamlDocumentsCache.cache.delete(document.uri));

let requestSchema;
const server = new YAMLServerInit(
    connection,
    settings,
    workspaceContext,
    uri => requestSchema(uri),
    new TelemetryImpl(connection)
);
// Replaces the handler that the server registered, to apply the schemas before the first request. The server would
// otherwise take its associations only from the yaml settings, which it asks the client for once it is initialized,
// and answer the requests that arrive meanwhile without them. The settings it asks for later have no yaml section, so
// the associations stay.
connection.onInitialize(async params => {
    const schemas = params.initializationOptions?.schemas ?? [];
    requestSchema = schemaRequestService(schemas);
    const result = await server.connectionInitialized(params);
    const associations = Object.fromEntries(
        schemas.filter(({ fileMatch }) => fileMatch?.length > 0).map(({ uri, fileMatch }) => [uri, fileMatch])
    );
    await server.settingsHandler.setConfiguration({ yaml: { schemas: associations } });
    checkWithoutTheClient(server);
    return result;
});
server.start();

/**
 * Checks documents as the server does, without asking the client first whether to: a check would wait for its answer.
 * It publishes the diagnostics of the version it checked only while that version is open, as the JSON server does.
 */
function checkWithoutTheClient({ validationHandler, languageService }) {
    validationHandler.validateTextDocument = document =>
        publishChecked(connection, settings.documents, document, async document => {
            const diagnostics = await languageService.doValidation(document, false);
            // As yaml-language-server's own check: its warnings are errors.
            const errors = diagnostics.map(diagnostic =>
                diagnostic.severity === DiagnosticSeverity.Warning
                    ? { ...diagnostic, severity: DiagnosticSeverity.Error }
                    : diagnostic
            );
            return removeDuplicatesObj(errors);
        });
}
