using Darp.CodeEditor.CSharpScript.Server;

// The folder of .NET's XML docs: the SDK's reference pack in a development build, helpers/framework-docs when published.
string frameworkDocs = args[0];

// Standard input closing ends the server, which is how it ends with an app that was killed.
return await new ScriptServer(Console.OpenStandardInput(), Console.OpenStandardOutput(), frameworkDocs).RunAsync();
