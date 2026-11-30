using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>The istestproject members of <see cref="CoverageMeasurement"/>.</summary>
public static partial class CoverageMeasurement
{
	private static bool IsTestProject(string fullPath)
	{
		try
		{
			var text = File.ReadAllText(fullPath); // nosemgrep

			return text.Contains("<IsTestProject>true", StringComparison.OrdinalIgnoreCase)
				|| (Path.GetFileNameWithoutExtension(fullPath).Contains("Test", StringComparison.OrdinalIgnoreCase)
					&& _testFrameworkMarkers.Any(marker => text.Contains(marker, StringComparison.OrdinalIgnoreCase)));
		}
		catch (IOException)
		{
			return false;
		}
	}
}
