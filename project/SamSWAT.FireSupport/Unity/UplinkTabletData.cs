using System;
using System.IO;
using System.IO.Compression;

namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// The TSC Uplink tablet model (file "TSCTAB1"): the EXO-7 wrist tablet's device, without its straps
/// and without the suit's armored housing. tools/uplink-tablet/make_tsctab.py makes it from the EXO-7 files.
/// Tablet space, metres, real size: +X is the picture's long side (the key pad end is at +X),
/// +Y is the picture's short side, +Z points into the device (the glass faces -Z),
/// and the origin is the picture's centre on the glass.
/// This file has no Unity types, so that the regression tests can read the real file.
/// </summary>
internal sealed class UplinkTabletData
{
	public const int MaxVertices = 65535;
	private const int MaxIndices = 3_000_000;
	private static readonly byte[] Magic = { (byte)'T', (byte)'S', (byte)'C', (byte)'T', (byte)'A', (byte)'B', (byte)'1', 0 };

	/// <summary>x, y, z of each vertex, in that order.</summary>
	public float[] Positions = Array.Empty<float>();

	/// <summary>x, y, z of each vertex's normal (one unit long).</summary>
	public float[] Normals = Array.Empty<float>();

	/// <summary>u, v of each vertex.</summary>
	public float[] Uvs = Array.Empty<float>();

	/// <summary>Three vertex numbers for each triangle.</summary>
	public int[] Indices = Array.Empty<int>();

	public float PictureHalfWidth;
	public float PictureHalfHeight;
	public float PictureLift;
	public readonly float[] BoundsMin = new float[3];
	public readonly float[] BoundsMax = new float[3];

	public int VertexCount => Positions.Length / 3;

	/// <summary>Reads the file as it is built into the plugin (raw deflate).</summary>
	public static UplinkTabletData ReadPacked(byte[] packed)
	{
		if (packed == null || packed.Length == 0)
		{
			throw new InvalidDataException("the Uplink tablet file is empty");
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

	public static UplinkTabletData Read(byte[] raw)
	{
		if (raw == null || raw.Length < Magic.Length + 8)
		{
			throw new InvalidDataException("not an Uplink tablet file");
		}

		for (int i = 0; i < Magic.Length; i++)
		{
			if (raw[i] != Magic[i])
			{
				throw new InvalidDataException("not an Uplink tablet file");
			}
		}

		using var reader = new BinaryReader(new MemoryStream(raw, Magic.Length, raw.Length - Magic.Length));
		uint vertexCount = reader.ReadUInt32();
		uint indexCount = reader.ReadUInt32();
		if (vertexCount < 3 || vertexCount > MaxVertices)
		{
			throw new InvalidDataException($"the Uplink tablet file has {vertexCount} vertices (3 to {MaxVertices} allowed)");
		}

		if (indexCount < 3 || indexCount % 3 != 0 || indexCount > MaxIndices)
		{
			throw new InvalidDataException($"the Uplink tablet file has a broken index count ({indexCount})");
		}

		long expected = Magic.Length + 8L + vertexCount * 32L + indexCount * 2L + 9 * 4L;
		if (raw.Length != expected)
		{
			throw new InvalidDataException($"the Uplink tablet file is {raw.Length} bytes, not {expected}");
		}

		int n = (int)vertexCount;
		var data = new UplinkTabletData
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
			int index = reader.ReadUInt16();
			if (index >= n)
			{
				throw new InvalidDataException("the Uplink tablet file points past its vertices");
			}

			data.Indices[i] = index;
		}

		data.PictureHalfWidth = ReadFinite(reader);
		data.PictureHalfHeight = ReadFinite(reader);
		data.PictureLift = ReadFinite(reader);
		for (int k = 0; k < 3; k++)
		{
			data.BoundsMin[k] = ReadFinite(reader);
		}

		for (int k = 0; k < 3; k++)
		{
			data.BoundsMax[k] = ReadFinite(reader);
		}

		data.Validate();
		return data;
	}

	private void Validate()
	{
		if (!(PictureHalfWidth > 0.005f && PictureHalfWidth < 0.2f &&
		      PictureHalfHeight > 0.005f && PictureHalfHeight <= PictureHalfWidth &&
		      PictureLift > 0f && PictureLift < 0.005f))
		{
			throw new InvalidDataException("the Uplink tablet file's picture size is out of range");
		}

		// The picture's centre is the origin, on the glass: the device must hold the picture all round.
		if (!(BoundsMin[0] < -PictureHalfWidth && BoundsMax[0] > PictureHalfWidth &&
		      BoundsMin[1] < -PictureHalfHeight && BoundsMax[1] > PictureHalfHeight &&
		      BoundsMin[2] < 0f && BoundsMax[2] > 0.002f && BoundsMax[0] - BoundsMin[0] < 0.5f))
		{
			throw new InvalidDataException("the Uplink tablet file's size does not hold its picture");
		}

		const float Slack = 0.0001f;
		for (int i = 0; i < Positions.Length; i++)
		{
			int axis = i % 3;
			if (Positions[i] < BoundsMin[axis] - Slack || Positions[i] > BoundsMax[axis] + Slack)
			{
				throw new InvalidDataException("a vertex of the Uplink tablet lies outside the file's bounds");
			}
		}

		for (int i = 0; i < Normals.Length; i += 3)
		{
			float x = Normals[i];
			float y = Normals[i + 1];
			float z = Normals[i + 2];
			float lengthSquared = x * x + y * y + z * z;
			if (!(lengthSquared > 0.98f && lengthSquared < 1.02f))
			{
				throw new InvalidDataException("the Uplink tablet file has a normal that is not one unit long");
			}
		}
	}

	private static float ReadFinite(BinaryReader reader)
	{
		float value = reader.ReadSingle();
		if (float.IsNaN(value) || float.IsInfinity(value))
		{
			throw new InvalidDataException("the Uplink tablet file holds a number that is not finite");
		}

		return value;
	}
}
