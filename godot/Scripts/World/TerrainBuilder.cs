using Godot;

namespace Kruhac;

/// <summary>
/// Vykreslí DEM mriežku 513x513 ako ArrayMesh s hladkými normálami a
/// HeightMapShape3D kolíziou. Materiál je splatovaný PBR shader
/// (tráva/zem/šuter podľa sklonu a výšky).
/// </summary>
public static class TerrainBuilder
{
    public static MeshInstance3D Build(HeightField hf, Node3D parent)
    {
        int seg = GameConfig.TerrainSegments;
        int w = seg + 1;
        float[] grid = hf.MeshGrid;
        float x0 = hf.Bounds.X, z0 = hf.Bounds.Y;
        float cw = hf.CellW, cd = hf.CellD;

        // 1) hladké normály z centralných diferencií
        var normals = new Vector3[w * w];
        for (int iz = 0; iz < w; iz++)
        {
            int zm = Mathf.Max(0, iz - 1), zp = Mathf.Min(seg, iz + 1);
            for (int ix = 0; ix < w; ix++)
            {
                int xm = Mathf.Max(0, ix - 1), xp = Mathf.Min(seg, ix + 1);
                float hl = grid[iz * w + xm], hr = grid[iz * w + xp];
                float hd = grid[zm * w + ix], hu = grid[zp * w + ix];
                float dx = (hr - hl) / ((xp - xm) * cw);
                float dz = (hu - hd) / ((zp - zm) * cd);
                normals[iz * w + ix] = new Vector3(-dx, 1, -dz).Normalized();
            }
        }

        // 2) dva trojuholníky na bunku
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        for (int iz = 0; iz < seg; iz++)
        {
            for (int ix = 0; ix < seg; ix++)
            {
                int a = iz * w + ix;
                int b = iz * w + ix + 1;
                int c = (iz + 1) * w + ix;
                int d = (iz + 1) * w + ix + 1;
                AddVertex(st, grid, normals, w, a, x0, z0, cw, cd);
                AddVertex(st, grid, normals, w, c, x0, z0, cw, cd);
                AddVertex(st, grid, normals, w, b, x0, z0, cw, cd);
                AddVertex(st, grid, normals, w, b, x0, z0, cw, cd);
                AddVertex(st, grid, normals, w, c, x0, z0, cw, cd);
                AddVertex(st, grid, normals, w, d, x0, z0, cw, cd);
            }
        }
        st.GenerateTangents();
        ArrayMesh mesh = st.Commit();

        var mi = new MeshInstance3D { Name = "Terén", Mesh = mesh };
        mi.MaterialOverride = BuildMaterial();
        mi.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        parent.AddChild(mi);

        // 3) kolízia: HeightMapShape3D (rozmery mriežky, mierkované na metre)
        var body = new StaticBody3D { Name = "TerénKolízia" };
        var shape = new HeightMapShape3D
        {
            MapWidth = w,
            MapDepth = w,
            MapData = grid,
        };
        var cs = new CollisionShape3D
        {
            Shape = shape,
            Scale = new Vector3(cw, 1, cd),
            Position = new Vector3(x0 + seg * cw * 0.5f, 0, z0 + seg * cd * 0.5f),
        };
        body.AddChild(cs);
        parent.AddChild(body);

        GD.Print($"[terén] mesh {w * w} vrcholov, kolízia HeightMapShape3D {w}x{w}");
        return mi;
    }

    private static void AddVertex(SurfaceTool st, float[] grid, Vector3[] normals, int w,
                                  int idx, float x0, float z0, float cw, float cd)
    {
        int ix = idx % w, iz = idx / w;
        var pos = new Vector3(x0 + ix * cw, grid[idx], z0 + iz * cd);
        st.SetNormal(normals[idx]);
        st.SetUV(new Vector2(pos.X * 0.05f, pos.Z * 0.05f));
        st.AddVertex(pos);
    }

    private static ShaderMaterial BuildMaterial()
    {
        var shader = GD.Load<Shader>("res://Shaders/terrain.gdshader");
        var mat = new ShaderMaterial { Shader = shader };
        var grass = AssetTextures.LoadTexture("res://Data/terrain/grass_diffuse.jpg") ?? AssetTextures.White();
        var dirt = AssetTextures.LoadTexture("res://Data/terrain/dirt_diffuse.jpg") ?? AssetTextures.White();
        var normal = AssetTextures.LoadTexture("res://Data/terrain/terrain_normal.jpg") ?? AssetTextures.White();
        mat.SetShaderParameter("grass_tex", grass);
        mat.SetShaderParameter("dirt_tex", dirt);
        mat.SetShaderParameter("normal_tex", normal);
        return mat;
    }
}
