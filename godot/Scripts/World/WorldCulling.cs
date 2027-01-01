using System.Collections.Generic;
using Godot;

namespace Kruhac;

/// <summary>
/// Dištančné culling pre statické svetové chunky. Každý MeshInstance3D /
/// MultiMeshInstance3D, ktorý registrujeme, dostane visibility range podľa
/// GameConfig.RenderDistance — Godot ho potom vôbec neposiela do renderu.
/// Chunky musia mať origin v strede svojho priestoru (nie v 0,0,0), inak by
/// vzdialenosť vyšla od začiatku mapy a culling by nefungoval.
/// </summary>
public static class WorldCulling
{
    private static readonly List<GeometryInstance3D> Nodes = new();
    private static float _applied = -1f;

    public static void Clear()
    {
        Nodes.Clear();
        _applied = -1f;
    }

    public static void Register(GeometryInstance3D node)
    {
        if (node == null) return;
        node.VisibilityRangeBegin = 0f;
        node.VisibilityRangeEndMargin = 60f;
        node.VisibilityRangeFadeMode = GeometryInstance3D.VisibilityRangeFadeModeEnum.Self;
        Nodes.Add(node);
    }

    /// <summary>Volá Main každý snímok — prepíše range len pri zmene nastavenia.</summary>
    public static void Apply(float distance)
    {
        distance = Mathf.Clamp(distance, GameConfig.MinRenderDistance, GameConfig.MaxRenderDistance);
        if (Mathf.IsEqualApprox(distance, _applied)) return;
        _applied = distance;
        foreach (var n in Nodes)
        {
            if (!GodotObject.IsInstanceValid(n)) continue;
            n.VisibilityRangeEnd = distance - 20f;
            n.VisibilityRangeEndMargin = 60f;
        }
    }

    /// <summary>Commitne SurfaceTool a posunie vrcholy o −offset, aby uzol mohol
    /// sedieť v strede svojho chunku (SurfaceTool nemá vlastný transform).
    /// Normály, UV a farby ostávajú nedotknuté.</summary>
    public static ArrayMesh CommitShifted(SurfaceTool st, Vector3 offset)
    {
        var arrays = st.CommitToArrays();
        if (arrays == null) return null;
        var verts = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
        if (verts.Length == 0) return null;
        for (int i = 0; i < verts.Length; i++)
            verts[i] = new Vector3(verts[i].X - offset.X, verts[i].Y - offset.Y, verts[i].Z - offset.Z);
        arrays[(int)Mesh.ArrayType.Vertex] = verts;
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }
}

/// <summary>
/// Zoskupuje quady do priestorových buniek (chunkov) po 300 m. Každý quad sa
/// pošle celý do bunky podľa svojho stredu; pri commit-e vznikne jeden
/// MeshInstance3D na bunku s originom v jej strede a zaregistruje sa do
/// WorldCulling — ďaleka a zadná časť sveta sa potom vôbec nevykresľuje.
/// </summary>
public sealed class ChunkBatch
{
    public const float Cell = 300f;

    private readonly Dictionary<long, SurfaceTool> _tools = new();
    private readonly Dictionary<long, Vector3> _centers = new();

    private (SurfaceTool Tool, Vector3 Center) CellFor(Vector3 centroid)
    {
        int cx = Mathf.FloorToInt(centroid.X / Cell);
        int cz = Mathf.FloorToInt(centroid.Z / Cell);
        long key = ((long)cx << 32) ^ (uint)cz;
        if (!_tools.TryGetValue(key, out var st))
        {
            var center = new Vector3((cx + 0.5f) * Cell, 0f, (cz + 0.5f) * Cell);
            st = new SurfaceTool();
            st.Begin(Mesh.PrimitiveType.Triangles);
            _tools[key] = st;
            _centers[key] = center;
        }
        return (st, _centers[key]);
    }

    private static void Vert(SurfaceTool st, Vector3 p, Vector3 n, Vector2 uv, Vector3 center)
    {
        st.SetNormal(n);
        st.SetUV(uv);
        st.AddVertex(p - center);
    }

    /// <summary>Quad s normálou z krížového súčinu (rovnaké správanie ako pôvodné RoadBuilder.Quad).</summary>
    public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float u0, float u1, float v0, float v1)
    {
        var n = (b - a).Cross(d - a).Normalized();
        if (n.Y < 0) n = -n;
        var (st, center) = CellFor((a + b + c + d) * 0.25f);
        Vert(st, a, n, new Vector2(u0, v0), center);
        Vert(st, b, n, new Vector2(u1, v0), center);
        Vert(st, c, n, new Vector2(u1, v1), center);
        Vert(st, a, n, new Vector2(u0, v0), center);
        Vert(st, c, n, new Vector2(u1, v1), center);
        Vert(st, d, n, new Vector2(u0, v1), center);
    }

    /// <summary>Trojuholník (vejár ostrovčeka) — vinutie volí volajúci, normála je daná.</summary>
    public void Tri(Vector3 a, Vector3 b, Vector3 c, Vector3 n, Vector2 ua, Vector2 ub, Vector2 uc)
    {
        var (st, center) = CellFor((a + b + c) / 3f);
        Vert(st, a, n, ua, center);
        Vert(st, b, n, ub, center);
        Vert(st, c, n, uc, center);
    }

    /// <summary>Quad s pevne danou normálou (obruby, voda). Ak vinutie mieri proti
    /// normále, prehodí b/d — inak by zvislá stena obruby z cesty zmizla (cull back).</summary>
    public void QuadN(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 n, float u0, float u1, float v0, float v1)
    {
        if ((b - a).Cross(d - a).Dot(n) < 0) (b, d) = (d, b);
        var (st, center) = CellFor((a + b + c + d) * 0.25f);
        Vert(st, a, n, new Vector2(u0, v0), center);
        Vert(st, b, n, new Vector2(u1, v0), center);
        Vert(st, c, n, new Vector2(u1, v1), center);
        Vert(st, a, n, new Vector2(u0, v0), center);
        Vert(st, c, n, new Vector2(u1, v1), center);
        Vert(st, d, n, new Vector2(u0, v1), center);
    }

    /// <summary>Vytvorí MeshInstance3D na bunku, zaregistruje culling a vráti prvý vytvorený uzol.</summary>
    public MeshInstance3D CommitAll(Node3D parent, string name, Material mat, bool castShadow = false)
    {
        MeshInstance3D first = null;
        foreach (var kv in _tools)
        {
            var center = _centers[kv.Key];
            // vrcholy sú už lokálne (Vert odčítava center) — commit bez ďalšieho posunu,
            // inak by mesh skončil posunutý o celý center bunky bokom
            // tangenty pre normálové mapy (cesty, chodníky, koľajnice)
            kv.Value.GenerateTangents();
            var mesh = kv.Value.Commit();
            if (mesh == null || mesh.GetSurfaceCount() == 0) continue;
            var mi = new MeshInstance3D
            {
                Name = name,
                Mesh = mesh,
                Position = center,
                MaterialOverride = mat,
                CastShadow = castShadow ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off,
            };
            parent.AddChild(mi);
            WorldCulling.Register(mi);
            first ??= mi;
        }
        return first;
    }
}
