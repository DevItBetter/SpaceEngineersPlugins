using System;
using VRage.Plugins;

namespace DamageReport;

public class Plugin : IPlugin, IDisposable
{
	public const string Name = "Damage Report";

	public static Plugin Instance { get; private set; }

	public void Init(object gameInstance)
	{
		Instance = this;
	}

	public void Update()
	{
	}

	public void Dispose()
	{
		Instance = null;
	}
}
