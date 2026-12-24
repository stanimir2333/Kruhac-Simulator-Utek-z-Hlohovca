using Godot;

namespace Kruhac;

/// <summary>
/// Vykreslí DEM mriežku 513x513 po častiach 8x8 (64x64 buniek), aby frustum
/// a dištančný culling vedeli vynechať terén za chrbtom a v diaľke. Každý chunk
/// má origin v strede svojej časti a vrcholy lokálne (zdieľané hrany sú
/// duplikované). UV ostáva vo svetových súradniciach presne ako predtým —
/// shader aj tak počíta textúry z world_pos. Kolízia je jedna
/// HeightMapShape3D nad celou mriežkou, nezmenená.
/// </summary>
public static class TerrainBuilder
{
    private const int Chunks = 8;   // 8x8 chunkoch, každý 64x64 buniek

    public static MeshInstance3D Build(HeightField hf, Node3D parent)
    {
        int seg = GameConfig.TerrainSegments;
        int w = seg + 1;
        float[] grid = hf.MeshGrid;
        float x0 = hf.Bounds.X, z0 = hf.Bounds.Y;
        float cw = hf.CellW, cd = hf.CellD;

        // 1) hladké normály z centralných diferencií (globálna mriežka)
        var normals = new Vector3[w * w];
        var tangents = new float[w * w * 4];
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
                int vi = iz * w + ix;
                normals[vi] = new Vector3(-dx, 1, -dz).Normalized();
                // tangent pozdĺž +X (UV.x rastie s X), w = −1 pre bitangent +Z
                var tan = new Vector3(1f, dx, 0f).Normalized();
                tangents[vi * 4] = tan.X;
                tangents[vi * 4 + 1] = tan.Y;
                tangents[vi * 4 + 2] = tan.Z;
                tangents[vi * 4 + 3] = -1f;
            }
        }

        // 2) jeden ShaderMaterial pre všetky chunky (nie 64 inštancií)
        var mat = BuildMaterial();

        int cells = seg / Chunks;   // 64 buniek na chunk
        int cwVerts = cells + 1;
        int chunkVerts = cwVerts * cwVerts;
        int chunkIndices = cells * cells * 6;
        int totalVerts = 0;
        MeshInstance3D first = null;
        for (int cz = 0; cz < Chunks; cz++)
        {
            for (int cx = 0; cx < Chunks; cx++)
            {
                int ix0 = cx * cells, iz0 = cz * cells;
                int ix1 = ix0 + cells, iz1 = iz0 + cells;
                // stred chunku vo svetových súradniciach; Y ostáva 0
                var center = new Vector3(x0 + (ix0 + cells * 0.5f) * cw, 0f,
                                         z0 + (iz0 + cells * 0.5f) * cd);

                var verts = new Vector3[chunkVerts];
                var nrms = new Vector3[chunkVerts];
                var uvs = new Vector2[chunkVerts];
                var tans = new float[chunkVerts * 4];
                var idx = new int[chunkIndices];
                int vi = 0;
                for (int iz = iz0; iz <= iz1; iz++)
                {
                    for (int ix = ix0; ix <= ix1; ix++)
                    {
                        int gi = iz * w + ix;
                        var pos = new Vector3(x0 + ix * cw, grid[gi], z0 + iz * cd);
                        verts[vi] = pos - center;
                        nrms[vi] = normals[gi];
                        // UV zostáva vo svetových súradniciach, nie lokálnych
                        uvs[vi] = new Vector2(pos.X * 0.05f, pos.Z * 0.05f);
                        int ti = gi * 4;
                        tans[vi * 4] = tangents[ti];
                        tans[vi * 4 + 1] = tangents[ti + 1];
                        tans[vi * 4 + 2] = tangents[ti + 2];
                        tans[vi * 4 + 3] = tangents[ti + 3];
                        vi++;
                    }
                }
                int ii = 0;
                for (int iz = 0; iz < cells; iz++)
                {
                    for (int ix = 0; ix < cells; ix++)
                    {
                        int a = iz * cwVerts + ix;
                        int b = a + 1;
                        int c = a + cwVerts;
                        int d = c + 1;
                        // rovnaké vinutie ako pôvodné SurfaceTool trojuholníky (a,c,b) (b,c,d)
                        idx[ii++] = a; idx[ii++] = c; idx[ii++] = b;
                        idx[ii++] = b; idx[ii++] = c; idx[ii++] = d;
                    }
                }
                var arrays = new Godot.Collections.Array();
                arrays.Resize((int)Mesh.ArrayType.Max);
                arrays[(int)Mesh.ArrayType.Vertex] = verts;
                arrays[(int)Mesh.ArrayType.Normal] = nrms;
                arrays[(int)Mesh.ArrayType.Tangent] = tans;
                arrays[(int)Mesh.ArrayType.TexUV] = uvs;
                arrays[(int)Mesh.ArrayType.Index] = idx;
                var mesh = new ArrayMesh();
                mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
                totalVerts += chunkVerts;

                var mi = new MeshInstance3D
                {
                    Name = $"Terén_X{cx}_Z{cz}",
                    Mesh = mesh,
                    Position = center,
                    MaterialOverride = mat,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                };
                parent.AddChild(mi);
                WorldCulling.Register(mi);
                first ??= mi;
            }
        }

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

        GD.Print($"[terén] mesh {totalVerts} vrcholov v {Chunks * Chunks} chunkoch ({cells}x{cells} buniek), kolízia HeightMapShape3D {w}x{w}");
        return first;
    }

    private static ShaderMaterial BuildMaterial()
    {
        var shader = GD.Load<Shader>("res://Shaders/terrain.gdshader");
        var mat = new ShaderMaterial { Shader = shader };
        var grass = AssetTextures.LoadTexture("res://Data/terrain/grass_diffuse.jpg") ?? AssetTextures.White();
        var dirt = AssetTextures.LoadTexture("res://Data/terrain/dirt_diffuse.jpg") ?? AssetTextures.White();
        var normal = AssetTextures.LoadTexture("res://Data/terrain/terrain_normal.jpg") ?? AssetTextures.White();
        var grassRough = AssetTextures.LoadTexture("res://Data/terrain/grass_roughness.jpg") ?? AssetTextures.White();
        mat.SetShaderParameter("grass_tex", grass);
        mat.SetShaderParameter("dirt_tex", dirt);
        mat.SetShaderParameter("normal_tex", normal);
        mat.SetShaderParameter("grass_rough_tex", grassRough);
        return mat;
    }
}
