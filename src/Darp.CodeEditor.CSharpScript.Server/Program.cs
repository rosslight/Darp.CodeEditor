using Darp.CodeEditor.CSharpScript.Server;

// The folders of the shared frameworks' XML docs, the SDK's reference packs in a development build and
// helpers/framework-docs when published, then those of the frameworks that run the app.
string[] frameworkFolders = args;

// Standard input closing ends the server, which is how it ends with an app that was killed.
return await new ScriptServer(Console.OpenStandardInput(), Console.OpenStandardOutput(), frameworkFolders).RunAsync();
