using System.Collections.Generic;

// The two things Model.cs uses from elsewhere, so the test needs no game files.
namespace VRageMath
{
	public struct Vector3D
	{
		public Vector3D(double x, double y, double z)
		{
		}
	}
}

namespace SacrificialStockpileManager
{
	internal static class Items
	{
		public static Dictionary<string, double> Decode(string text) => new Dictionary<string, double>();

		public static string Category(string key) => key.Split('/')[0];
	}
}
