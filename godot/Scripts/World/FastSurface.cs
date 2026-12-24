using System.Collections.Generic;
using Godot;

namespace Kruhac;

/// <summary>
/// Rýchly náhradník za SurfaceTool pre statickú geometriu. SurfaceTool volá
/// natívny engine pri každom vrchole (SetNormal/SetUV/SetColor/AddVertex),
/// čo pri 6 000 budovách trvalo ~12 s. Táto trieda zbiera dáta v spravovaných
/// zoznamoch a ArrayMesh vytvorí naraz jedným volaním.
/// </summary>
public sealed class FastSurface
{
    private readonly List<Vector3> _verts;
    private readonly List<Vector3> _normals;
    private readonly List<Vector2> _uvs;
    private readonly List<Color> _colors;
    private readonly List<int> _indices;
    private Vector3 _normal = Vector3.Up;
    private Vector2 _uv;
    private Color _color = Colors.White;
    private bool _hasColors;

    public FastSurface(int capacity = 0)
    {
        _verts = new List<Vector3>(capacity);
        _normals = new List<Vector3>(capacity);
        _uvs = new List<Vector2>(capacity);
        _colors = new List<Color>(capacity);
        _indices = new List<int>(capacity * 2);
    }

    public int VertexCount => _verts.Count;

    public void Begin(Mesh.PrimitiveType type) { }

    public void SetNormal(Vector3 n) => _normal = n;
    public void SetUV(Vector2 uv) => _uv = uv;
    public void SetUV2(Vector2 uv) { }

    public void SetColor(Color c)
    {
        _color = c;
        _hasColors = true;
    }

    public void AddVertex(Vector3 p)
    {
        _verts.Add(p);
        _normals.Add(_normal);
        _uvs.Add(_uv);
        _colors.Add(_color);
        _indices.Add(_verts.Count - 1);
    }

    /// <summary>Obojsmerný quad ako 4 zdieľané vrcholy + 6 indexov (namiesto
    /// 6 vrcholov). Vinutie sa otočí podľa normály rovnako ako pri trojuholníkoch.</summary>
    public void AddQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 n,
                        Vector2 ta, Vector2 tb, Vector2 tc, Vector2 td,
                        Color ca, Color cb, Color cc, Color cd)
    {
        int b0 = _verts.Count;
        _verts.Add(a); _normals.Add(n); _uvs.Add(ta); _colors.Add(ca);
        _verts.Add(b); _normals.Add(n); _uvs.Add(tb); _colors.Add(cb);
        _verts.Add(c); _normals.Add(n); _uvs.Add(tc); _colors.Add(cc);
        _verts.Add(d); _normals.Add(n); _uvs.Add(td); _colors.Add(cd);
        if ((b - a).Cross(c - a).Dot(n) > 0)
        {
            _indices.Add(b0); _indices.Add(b0 + 2); _indices.Add(b0 + 1);
            _indices.Add(b0); _indices.Add(b0 + 3); _indices.Add(b0 + 2);
        }
        else
        {
            _indices.Add(b0); _indices.Add(b0 + 1); _indices.Add(b0 + 2);
            _indices.Add(b0); _indices.Add(b0 + 2); _indices.Add(b0 + 3);
        }
    }

    /// <summary>Vytvorí ArrayMesh; voliteľne posunie všetky vrcholy o −offset.</summary>
    public ArrayMesh ToMesh(Vector3 offset = default, bool withColors = true)
    {
        int n = _verts.Count;
        if (n == 0) return null;
        var verts = new Vector3[n];
        var normals = new Vector3[n];
        var uvs = new Vector2[n];
        var colors = _hasColors && withColors ? new Color[n] : null;
        var indices = _indices.ToArray();
        for (int i = 0; i < n; i++)
        {
            verts[i] = _verts[i] - offset;
            normals[i] = _normals[i];
            uvs[i] = _uvs[i];
            if (colors != null) colors[i] = _colors[i];
        }
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = verts;
        arrays[(int)Mesh.ArrayType.Normal] = normals;
        arrays[(int)Mesh.ArrayType.TexUV] = uvs;
        if (colors != null) arrays[(int)Mesh.ArrayType.Color] = colors;
        arrays[(int)Mesh.ArrayType.Index] = indices;
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        _verts.Clear();
        _normals.Clear();
        _uvs.Clear();
        _colors.Clear();
        _indices.Clear();
        return mesh;
    }
}
