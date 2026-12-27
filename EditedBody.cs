using System.IO;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace CrawlerTrailers;

// The game's body model cannot be read, so the reshaped one is loaded from a file beside the mod.
internal static class EditedBody
{
    static Mesh mesh;

    public static Mesh Get()
    {
        if (mesh != null) return mesh;
        var path = Path.Combine(Path.GetDirectoryName(typeof(EditedBody).Assembly.Location), "CrawlerTrailers.mesh");
        using var file = new BinaryReader(File.OpenRead(path));

        int count = file.ReadInt32();
        var vertices = new Il2CppStructArray<Vector3>(count);
        var normals = new Il2CppStructArray<Vector3>(count);
        var uv = new Il2CppStructArray<Vector2>(count);
        for (int i = 0; i < count; i++)
        {
            vertices[i] = new Vector3(file.ReadSingle(), file.ReadSingle(), file.ReadSingle());
            normals[i] = new Vector3(file.ReadSingle(), file.ReadSingle(), file.ReadSingle());
            uv[i] = new Vector2(file.ReadSingle(), file.ReadSingle());
        }

        var result = new Mesh { name = "TrailerBody" };
        result.vertices = vertices;
        result.normals = normals;
        result.uv = uv;
        int parts = file.ReadInt32();
        result.subMeshCount = parts;
        for (int p = 0; p < parts; p++)
        {
            var triangles = new Il2CppStructArray<int>(file.ReadInt32());
            for (int i = 0; i < triangles.Length; i++) triangles[i] = file.ReadInt32();
            result.SetTriangles(triangles, p);
        }
        result.RecalculateTangents();
        result.RecalculateBounds();
        return mesh = result;
    }
}
