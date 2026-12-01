using System.Runtime.CompilerServices;
using Darp.CodeEditor.CSharpScript.Runner;

// The interfaces of runner-side script APIs moved to Darp.CodeEditor.CSharpScript.Runner.Abstractions, so that script
// APIs build without the editor and Avalonia. Script APIs compiled against this assembly still find them here.
[assembly: TypeForwardedTo(typeof(IScriptSessionObject<,>))]
[assembly: TypeForwardedTo(typeof(IScriptGlobalsFactory<,>))]
[assembly: TypeForwardedTo(typeof(IScriptGlobalsFactory<>))]
