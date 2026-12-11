using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// Round 18, from your playtest of round 17: the aircraft camera's feed was still black, but for the rain and, faintly, you.
/// Most of the light on EFT's world is not Unity's own. The sky's light on everything (and the dark of rooms) is EFT's
/// <c>AmbientLight</c>, drawn after Unity's lights, and its lamps are its <c>LightManager</c>'s, each into command buffers
/// on the camera that draws. EFT hands those to its cameras one at a time as each draws
/// (<c>OnRenderObjectManager.OnRenderObject</c>), and to two cameras only: your view and the scope's. Any other camera gets the
/// sun alone, which in the shade and under cloud is next to nothing. The lens is handed to them as EFT hands its scope camera:
/// to every one of them each time the lens draws (the lamps are drawn for whichever camera is drawing then), and to the
/// ambient light once more before its first picture (it takes any camera at any time), so that the first picture is lit too.
/// Before the lens goes, it is taken back out of their tables and what they made for it is freed, so nothing of it is left
/// behind with them.
/// </summary>
internal sealed class FultonCameraLighting
{
	/// <summary>The camera the game's lighting is handed.</summary>
	internal readonly Camera Camera;

	private readonly List<OnRenderObjectConnector> _connectors = new();
	private bool _reported;

	private FultonCameraLighting(Camera camera)
	{
		Camera = camera;
	}

	/// <summary>
	/// The game's lighting for <paramref name="camera"/> (its texture already set): the parts of it that EFT hands its cameras,
	/// found in the scene, and the ambient light given the camera now. <paramref name="found"/>: what was found, for the log.
	/// </summary>
	internal static FultonCameraLighting Attach(Camera camera, out string found)
	{
		var lighting = new FultonCameraLighting(camera);
		var names = new List<string>();
		foreach (OnRenderObjectConnector connector in UnityEngine.Object.FindObjectsOfType<OnRenderObjectConnector>())
		{
			if (connector == null)
			{
				continue;
			}

			lighting._connectors.Add(connector);
			names.Add(connector.GetType().Name);
		}

		for (int i = lighting._connectors.Count - 1; i >= 0; i--)
		{
			if (lighting._connectors[i] is AmbientLight)
			{
				lighting.Hand(i);
			}
		}

		found = names.Count > 0 ? string.Join(", ", names) : "none in the scene";
		return lighting;
	}

	/// <summary>While the camera draws (its OnRenderObject): each of them is handed it, as each of EFT's own cameras is.</summary>
	internal void OnRender()
	{
		for (int i = _connectors.Count - 1; i >= 0; i--)
		{
			Hand(i);
		}

		if (!_reported)
		{
			_reported = true;
			FireSupportPlugin.LogSource?.LogInfo($"TSC Fulton aircraft camera: the game's lighting on the feed, its buffers: {Buffers(Camera)}.");
		}
	}

	private void Hand(int index)
	{
		OnRenderObjectConnector connector = _connectors[index];
		if (connector == null)
		{
			_connectors.RemoveAt(index);
			return;
		}

		try
		{
			connector.ManualOnRenderObject(Camera);
		}
		catch (Exception ex)
		{
			_connectors.RemoveAt(index);
			FireSupportPlugin.LogSource?.LogWarning(
				$"TSC Fulton aircraft camera: the game's {connector.GetType().Name} is left off the feed ({ex.GetType().Name}: {ex.Message}).");
		}
	}

	/// <summary>
	/// Before the camera goes: its buffers off it, and it out of every table of cameras the game's lighting keeps (the tables
	/// of its buffers' managers and the ambient light's own), what they made for it freed. Returns how many tables it was in.
	/// </summary>
	internal int Detach()
	{
		int taken = 0;
		if (ReferenceEquals(Camera, null))
		{
			return taken;
		}

		if (Camera != null)
		{
			Camera.RemoveAllCommandBuffers();
		}

		foreach (OnRenderObjectConnector connector in _connectors)
		{
			if (connector == null)
			{
				continue;
			}

			try
			{
				taken += TakeOut(connector, Camera, true);
			}
			catch (Exception ex)
			{
				FireSupportPlugin.LogSource?.LogWarning(
					$"TSC Fulton aircraft camera: could not take it out of the game's {connector.GetType().Name} ({ex.GetType().Name}: {ex.Message}).");
			}
		}

		_connectors.Clear();
		return taken;
	}

	/// <summary>
	/// The camera out of one part's tables keyed by camera (the ambient light's own; with <paramref name="managers"/>, those of
	/// its buffer managers too, which keep each camera's buffer), what was made for it freed.
	/// </summary>
	private static int TakeOut(object owner, Camera camera, bool managers)
	{
		int taken = 0;
		for (Type type = owner.GetType(); type != null && type != typeof(MonoBehaviour) && type != typeof(object); type = type.BaseType)
		{
			foreach (FieldInfo field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
			{
				if (IsCameraTable(field.FieldType))
				{
					if (field.GetValue(owner) is IDictionary table && table.Contains(camera))
					{
						object made = table[camera];
						table.Remove(camera);
						(made as IDisposable)?.Dispose();
						taken++;
					}
				}
				else if (managers && field.FieldType == typeof(CommandBufferManager) && field.GetValue(owner) is { } buffers)
				{
					taken += TakeOut(buffers, camera, false);
				}
			}
		}

		return taken;
	}

	private static bool IsCameraTable(Type type) =>
		type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Dictionary<,>) && type.GetGenericArguments()[0] == typeof(Camera);

	/// <summary>The camera's command buffers by when they run, for the log: what the game's lighting has put on it.</summary>
	private static string Buffers(Camera camera)
	{
		var sb = new StringBuilder();
		foreach (CameraEvent when in Enum.GetValues(typeof(CameraEvent)))
		{
			CommandBuffer[] buffers = camera.GetCommandBuffers(when);
			if (buffers.Length == 0)
			{
				continue;
			}

			sb.Append(sb.Length > 0 ? "; " : string.Empty).Append(when).Append(": ");
			for (int i = 0; i < buffers.Length; i++)
			{
				sb.Append(i > 0 ? ", " : string.Empty).Append(buffers[i].name);
			}
		}

		return sb.Length > 0 ? sb.ToString() : "none";
	}
}
