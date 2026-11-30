using Darp.CodeEditor.CSharpScript.Server;

// The folders of the frameworks' XML docs: the SDK's reference packs in a development build, helpers/framework-docs when
// published.
string[] frameworkDocs = args;

// Standard input closing ends the server, which is how it ends with an app that was killed.
return await new ScriptServer(Console.OpenStandardInput(), Console.OpenStandardOutput(), frameworkDocs).RunAsync();
