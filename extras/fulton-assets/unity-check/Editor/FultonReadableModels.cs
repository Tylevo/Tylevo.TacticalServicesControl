using UnityEditor;

// Keeps the check FBX meshes readable so their triangle winding can be measured.
public sealed class FultonReadableModels : AssetPostprocessor
{
	private void OnPreprocessModel()
	{
		if (assetPath.Contains("FultonFbx"))
		{
			((ModelImporter)assetImporter).isReadable = true;
		}
	}
}
