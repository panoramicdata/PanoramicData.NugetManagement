namespace PanoramicData.NugetManagement.Test;

/// <summary>Owns a scratch directory for a test class and removes it afterwards.</summary>
public abstract class B3ScratchRootTestBase : TestWithOutput, IDisposable
{
	protected B3ScratchRootTestBase(ITestOutputHelper output, string prefix) : base(output)
		=> Root = Directory.CreateTempSubdirectory(prefix).FullName;

	/// <summary>The scratch directory.</summary>
	protected string Root { get; }

	/// <inheritdoc />
	public void Dispose()
	{
		try
		{
			Directory.Delete(Root, recursive: true);
		}
		catch (IOException)
		{
			// A locked temp file (e.g. an obj/ lock left by a failed build) is not worth failing the
			// test that produced it.
		}

		GC.SuppressFinalize(this);
	}
}
