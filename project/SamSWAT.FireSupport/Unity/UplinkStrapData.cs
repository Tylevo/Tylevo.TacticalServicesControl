using System;
using System.IO;
using System.IO.Compression;

// The regression tests compile this file with null checks on; the plugin does not.
#nullable enable

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// The arm tablet's straps (file "TSCSTR1"), from the original CGTrader model ("Helper").
/// They are in the same tablet space as <see cref="UplinkTabletData"/>: metres, real size, +X the picture's
/// long side (the key pad end), +Y its short side, +Z into the device, origin the picture's centre on the glass.
/// tools/uplink-tablet/make_tscstraps.py makes the file. No Unity types (regression tests).
/// </summary>
internal sealed class UplinkStrapData
{
	public const int MaxVertices = 400_000;
	private const int MaxIndices = 3_000_000;
	private static readonly byte[] Magic = { (byte)'T', (byte)'S', (byte)'C', (byte)'S', (byte)'T', (byte)'R', (byte)'1', 0 };

	public float[] Positions = Array.Empty<float>();
	public float[] Normals = Array.Empty<float>();
	public float[] Uvs = Array.Empty<float>();
	public int[] Indices = Array.Empty<int>();
	public readonly float[] BoundsMin = new float[3];
	public readonly float[] BoundsMax = new float[3];

	public int VertexCount => Positions.Length / 3;

	public static UplinkStrapData ReadPacked(byte[] packed)
	{
		if (packed == null || packed.Length == 0)
		{
			throw new InvalidDataException("the strap file is empty");
		}

		byte[] raw;
		using (var input = new MemoryStream(packed))
		using (var inflate = new DeflateStream(input, CompressionMode.Decompress))
		using (var output = new MemoryStream())
		{
			inflate.CopyTo(output);
			raw = output.ToArray();
		}

		return Read(raw);
	}

	public static UplinkStrapData Read(byte[] raw)
	{
		if (raw == null || raw.Length < Magic.Length + 8)
		{
			throw new InvalidDataException("not a strap file");
		}

		for (int i = 0; i < Magic.Length; i++)
		{
			if (raw[i] != Magic[i])
			{
				throw new InvalidDataException("not a strap file");
			}
		}

		using var reader = new BinaryReader(new MemoryStream(raw, Magic.Length, raw.Length - Magic.Length));
		uint vertexCount = reader.ReadUInt32();
		uint indexCount = reader.ReadUInt32();
		if (vertexCount < 3 || vertexCount > MaxVertices)
		{
			throw new InvalidDataException($"the strap file has {vertexCount} vertices (3 to {MaxVertices} allowed)");
		}

		if (indexCount < 3 || indexCount % 3 != 0 || indexCount > MaxIndices)
		{
			throw new InvalidDataException($"the strap file has a broken index count ({indexCount})");
		}

		long expected = Magic.Length + 8L + vertexCount * 32L + indexCount * 4L + 6 * 4L;
		if (raw.Length != expected)
		{
			throw new InvalidDataException($"the strap file is {raw.Length} bytes, not {expected}");
		}

		int n = (int)vertexCount;
		var data = new UplinkStrapData
		{
			Positions = new float[n * 3],
			Normals = new float[n * 3],
			Uvs = new float[n * 2],
			Indices = new int[indexCount]
		};
		for (int i = 0; i < n; i++)
		{
			for (int k = 0; k < 3; k++)
			{
				data.Positions[i * 3 + k] = ReadFinite(reader);
			}

			for (int k = 0; k < 3; k++)
			{
				data.Normals[i * 3 + k] = ReadFinite(reader);
			}

			data.Uvs[i * 2] = ReadFinite(reader);
			data.Uvs[i * 2 + 1] = ReadFinite(reader);
		}

		for (int i = 0; i < data.Indices.Length; i++)
		{
			uint index = reader.ReadUInt32();
			if (index >= vertexCount)
			{
				throw new InvalidDataException("the strap file points past its vertices");
			}

			data.Indices[i] = (int)index;
		}

		for (int k = 0; k < 3; k++)
		{
			data.BoundsMin[k] = ReadFinite(reader);
		}

		for (int k = 0; k < 3; k++)
		{
			data.BoundsMax[k] = ReadFinite(reader);
		}

		const float Slack = 0.0001f;
		for (int i = 0; i < data.Positions.Length; i++)
		{
			int axis = i % 3;
			if (data.Positions[i] < data.BoundsMin[axis] - Slack || data.Positions[i] > data.BoundsMax[axis] + Slack)
			{
				throw new InvalidDataException("a strap vertex lies outside the file's bounds");
			}
		}

		// The straps go round an arm under the device: they reach well below the glass (+Z), not above it.
		if (!(data.BoundsMax[2] > 0.04f && data.BoundsMax[2] < 0.2f && data.BoundsMin[2] > -0.01f))
		{
			throw new InvalidDataException("the strap file's straps do not hang under the device");
		}

		return data;
	}

	private static float ReadFinite(BinaryReader reader)
	{
		float value = reader.ReadSingle();
		if (float.IsNaN(value) || float.IsInfinity(value))
		{
			throw new InvalidDataException("the strap file holds a number that is not finite");
		}

		return value;
	}
}
