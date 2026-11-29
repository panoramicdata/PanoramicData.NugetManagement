namespace PanoramicData.NugetManagement.Models;

/// <summary>
/// The packages the net11.0 targeting pack supplies itself, with the newest version it carries.
/// </summary>
/// <remarks>
/// Taken from <c>PackageOverrides.txt</c> in Microsoft.NETCore.App.Ref 11.0.0 (the <c>runtime.*</c>
/// native-asset packages are left out; nothing references those directly). A <c>PackageReference</c> at or
/// below the version listed is pruned, and NuGet raises NU1510, an error under TreatWarningsAsErrors.
/// </remarks>
public static class Net11PrunedPackages
{
	/// <summary>The target framework this list describes.</summary>
	public static string TargetFramework { get; } = "net11.0";

	/// <summary>Package id to the newest version the framework supplies.</summary>
	public static IReadOnlyDictionary<string, string> Versions { get; } = Parse(_packages);

	/// <summary>One package per line: its id, a space, then the newest version the framework supplies.</summary>
	private const string _packages = """
		Microsoft.CSharp 4.7.0
		Microsoft.Extensions.Caching.Abstractions 11.0.0
		Microsoft.Extensions.Configuration.Abstractions 11.0.0
		Microsoft.Extensions.DependencyInjection.Abstractions 11.0.0
		Microsoft.Extensions.Diagnostics.Abstractions 11.0.0
		Microsoft.Extensions.FileProviders.Abstractions 11.0.0
		Microsoft.Extensions.Hosting.Abstractions 11.0.0
		Microsoft.Extensions.Logging.Abstractions 11.0.0
		Microsoft.Extensions.Options 11.0.0
		Microsoft.Extensions.Primitives 11.0.0
		Microsoft.NETCore.App 2.2.8
		Microsoft.NETCore.DotNetHostPolicy 8.0.25
		Microsoft.NETCore.DotNetHostResolver 8.0.25
		Microsoft.NETCore.DotNetHost 8.0.25
		Microsoft.NETCore.Jit 2.0.8
		Microsoft.NETCore.Platforms 7.0.4
		Microsoft.NETCore.Runtime.CoreCLR 2.0.8
		Microsoft.NETCore.Targets 5.0.0
		Microsoft.NETCore.Windows.ApiSets 1.0.1
		Microsoft.VisualBasic 10.4.0
		Microsoft.Win32.Primitives 4.3.0
		Microsoft.Win32.Registry 5.0.0
		NETStandard.Library 2.0.3
		System.AppContext 4.3.0
		System.Buffers 5.0.0
		System.Collections.Concurrent 4.3.0
		System.Collections.Immutable 11.0.0
		System.Collections.NonGeneric 4.3.0
		System.Collections.Specialized 4.3.0
		System.Collections 4.3.0
		System.ComponentModel.Annotations 5.0.0
		System.ComponentModel.EventBasedAsync 4.3.0
		System.ComponentModel.Primitives 4.3.0
		System.ComponentModel.TypeConverter 4.3.0
		System.ComponentModel 4.3.0
		System.Console 4.3.1
		System.Data.Common 4.3.0
		System.Data.DataSetExtensions 4.5.0
		System.Diagnostics.Contracts 4.3.0
		System.Diagnostics.Debug 4.3.0
		System.Diagnostics.DiagnosticSource 11.0.0
		System.Diagnostics.FileVersionInfo 4.3.0
		System.Diagnostics.Process 4.3.0
		System.Diagnostics.StackTrace 4.3.0
		System.Diagnostics.TextWriterTraceListener 4.3.0
		System.Diagnostics.Tools 4.3.0
		System.Diagnostics.TraceSource 4.3.0
		System.Diagnostics.Tracing 4.3.0
		System.Drawing.Primitives 4.3.0
		System.Dynamic.Runtime 4.3.0
		System.Formats.Asn1 11.0.0
		System.Formats.Tar 11.0.0
		System.Globalization.Calendars 4.3.0
		System.Globalization.Extensions 4.3.0
		System.Globalization 4.3.0
		System.IO.Compression.ZipFile 4.3.0
		System.IO.Compression 4.3.0
		System.IO.FileSystem.AccessControl 5.0.0
		System.IO.FileSystem.DriveInfo 4.3.1
		System.IO.FileSystem.Primitives 4.3.0
		System.IO.FileSystem.Watcher 4.3.0
		System.IO.FileSystem 4.3.0
		System.IO.IsolatedStorage 4.3.0
		System.IO.MemoryMappedFiles 4.3.0
		System.IO.Pipelines 11.0.0
		System.IO.Pipes.AccessControl 5.0.0
		System.IO.Pipes 4.3.0
		System.IO.UnmanagedMemoryStream 4.3.0
		System.IO 4.3.0
		System.Linq.AsyncEnumerable 11.0.0
		System.Linq.Expressions 4.3.0
		System.Linq.Parallel 4.3.0
		System.Linq.Queryable 4.3.0
		System.Linq 4.3.0
		System.Memory 5.0.0
		System.Net.Http.Json 11.0.0
		System.Net.Http 4.3.4
		System.Net.NameResolution 4.3.0
		System.Net.NetworkInformation 4.3.0
		System.Net.Ping 4.3.0
		System.Net.Primitives 4.3.1
		System.Net.Requests 4.3.0
		System.Net.Security 4.3.2
		System.Net.ServerSentEvents 11.0.0
		System.Net.Sockets 4.3.0
		System.Net.WebHeaderCollection 4.3.0
		System.Net.WebSockets.Client 4.3.2
		System.Net.WebSockets 4.3.0
		System.Numerics.Vectors 5.0.0
		System.ObjectModel 4.3.0
		System.Private.DataContractSerialization 4.3.0
		System.Private.Uri 4.3.2
		System.Reflection.DispatchProxy 6.0.0
		System.Reflection.Emit.ILGeneration 4.7.0
		System.Reflection.Emit.Lightweight 4.7.0
		System.Reflection.Emit 4.7.0
		System.Reflection.Extensions 4.3.0
		System.Reflection.Metadata 11.0.0
		System.Reflection.Primitives 4.3.0
		System.Reflection.TypeExtensions 4.7.0
		System.Reflection 4.3.0
		System.Resources.Reader 4.3.0
		System.Resources.ResourceManager 4.3.0
		System.Resources.Writer 4.3.0
		System.Runtime.CompilerServices.Unsafe 7.0.0
		System.Runtime.CompilerServices.VisualC 4.3.0
		System.Runtime.Extensions 4.3.1
		System.Runtime.Handles 4.3.0
		System.Runtime.InteropServices.RuntimeInformation 4.3.0
		System.Runtime.InteropServices 4.3.0
		System.Runtime.Loader 4.3.0
		System.Runtime.Numerics 4.3.0
		System.Runtime.Serialization.Formatters 4.3.0
		System.Runtime.Serialization.Json 4.3.0
		System.Runtime.Serialization.Primitives 4.3.0
		System.Runtime.Serialization.Xml 4.3.0
		System.Runtime 4.3.1
		System.Security.AccessControl 6.0.1
		System.Security.Claims 4.3.0
		System.Security.Cryptography.Algorithms 4.3.1
		System.Security.Cryptography.Cng 5.0.0
		System.Security.Cryptography.Csp 4.3.0
		System.Security.Cryptography.Encoding 4.3.0
		System.Security.Cryptography.OpenSsl 5.0.0
		System.Security.Cryptography.Primitives 4.3.0
		System.Security.Cryptography.X509Certificates 4.3.2
		System.Security.Principal.Windows 5.0.0
		System.Security.Principal 4.3.0
		System.Security.SecureString 4.3.0
		System.Text.Encoding.CodePages 11.0.0
		System.Text.Encoding.Extensions 4.3.0
		System.Text.Encodings.Web 11.0.0
		System.Text.Encoding 4.3.0
		System.Text.Json 11.0.0
		System.Text.RegularExpressions 4.3.1
		System.Threading.AccessControl 11.0.0
		System.Threading.Channels 11.0.0
		System.Threading.Overlapped 4.3.0
		System.Threading.Tasks.Dataflow 11.0.0
		System.Threading.Tasks.Extensions 5.0.0
		System.Threading.Tasks.Parallel 4.3.0
		System.Threading.Tasks 4.3.0
		System.Threading.ThreadPool 4.3.0
		System.Threading.Thread 4.3.0
		System.Threading.Timer 4.3.0
		System.Threading 4.3.0
		System.ValueTuple 4.6.1
		System.Xml.ReaderWriter 4.3.1
		System.Xml.XDocument 4.3.0
		System.Xml.XmlDocument 4.3.0
		System.Xml.XmlSerializer 4.3.0
		System.Xml.XPath.XDocument 5.0.0
		System.Xml.XPath 4.3.0
		""";

	private static Dictionary<string, string> Parse(string lines)
	{
		var versions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

		foreach (var line in lines.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
		{
			var parts = line.Split(' ');
			versions[parts[0]] = parts[1];
		}

		return versions;
	}
}