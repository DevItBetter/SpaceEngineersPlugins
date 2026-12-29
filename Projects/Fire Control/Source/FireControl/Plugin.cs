using System;
using VRage.Plugins;

namespace FireControl;

public class Plugin : IPlugin, IDisposable
{
	public const string Name = "Fire Control";

	public void Init(object gameInstance)
	{
		StickLook.Apply();
	}

	public void Update()
	{
	}

	public void Dispose()
	{
		StickLook.Remove();
	}
}
