using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Text.Json;

namespace VRoidFallGuys.Core
{
    /// <summary>Raw access to a binary glTF container (.glb / .vrm).</summary>
    internal sealed class Glb
    {
        public readonly JsonElement Json;
        readonly byte[] _file;
        readonly int _binStart, _binLength;

        static readonly HashSet<string> UnsupportedRequired = new HashSet<string>
        {
            "KHR_draco_mesh_compression", "EXT_meshopt_compression", "KHR_texture_basisu", "EXT_texture_webp", "KHR_mesh_quantization"
        };

        public Glb(byte[] file)
        {
            _file = file;
            if (file.Length < 20 || BitConverter.ToUInt32(file, 0) != 0x46546C67)
                throw new InvalidDataException("This is not a VRM file.");
            if (BitConverter.ToUInt32(file, 4) != 2)
                throw new InvalidDataException("Only glTF 2.0 based VRM files are supported.");

            int at = 12;
            bool haveJson = false;
            while (at + 8 <= file.Length)
            {
                int length = checked((int)BitConverter.ToUInt32(file, at));
                uint type = BitConverter.ToUInt32(file, at + 4);
                at += 8;
                if (length > file.Length - at) throw new InvalidDataException("The VRM file is cut off. Try exporting or downloading it again.");
                if (type == 0x4E4F534A && !haveJson)
                {
                    using var doc = JsonDocument.Parse(new ReadOnlyMemory<byte>(file, at, length));
                    Json = doc.RootElement.Clone();
                    haveJson = true;
                }
                else if (type == 0x004E4942 && _binLength == 0) { _binStart = at; _binLength = length; }
                at += length;
            }
            if (!haveJson) throw new InvalidDataException("The VRM file has no model data.");

            foreach (var ext in Json.Arr("extensionsRequired"))
                if (UnsupportedRequired.Contains(ext.GetString() ?? ""))
                    throw new InvalidDataException($"This VRM uses {ext.GetString()}, which is not supported. Export it from VRoid Studio without extra compression.");
        }

        public ReadOnlySpan<byte> View(int index)
        {
            var v = Json.Arr("bufferViews")[index];
            if (v.Int("buffer", 0) != 0) throw new InvalidDataException("VRM files with external buffers are not supported.");
            int offset = v.Int("byteOffset", 0), length = v.Int("byteLength", 0);
            if (offset < 0 || length < 0 || (long)offset + length > _binLength) throw new InvalidDataException("The VRM file has a broken buffer.");
            return new ReadOnlySpan<byte>(_file, _binStart + offset, length);
        }

        /// <summary>Reads an accessor as floats, applying normalisation and sparse overrides.</summary>
        public float[] Floats(int accessor, out int width)
        {
            var a = Json.Arr("accessors")[accessor];
            int count = a.Int("count", 0);
            width = Width(a.Str("type"));
            int type = a.Int("componentType", 5126);
            bool normalized = a.Bool("normalized");
            var result = new float[count * width];
            if (a.TryGetProperty("bufferView", out var bv))
                Fill(result, count, width, type, normalized, bv.GetInt32(), a.Int("byteOffset", 0), null);

            if (a.TryGetProperty("sparse", out var sparse))
            {
                int n = sparse.Int("count", 0);
                var ind = sparse.GetProperty("indices");
                var val = sparse.GetProperty("values");
                var where = new float[n];
                Fill(where, n, 1, ind.Int("componentType", 5125), false, ind.GetProperty("bufferView").GetInt32(), ind.Int("byteOffset", 0), null);
                var map = new int[n];
                for (int i = 0; i < n; i++) map[i] = (int)where[i];
                Fill(result, n, width, type, normalized, val.GetProperty("bufferView").GetInt32(), val.Int("byteOffset", 0), map);
            }
            return result;
        }

        public int[] Ints(int accessor)
        {
            var a = Json.Arr("accessors")[accessor];
            int count = a.Int("count", 0), type = a.Int("componentType", 5125), size = Size(type);
            var result = new int[count];
            if (!a.TryGetProperty("bufferView", out var bv)) return result;
            var data = View(bv.GetInt32());
            int start = a.Int("byteOffset", 0);
            int stride = Json.Arr("bufferViews")[bv.GetInt32()].Int("byteStride", size);
            for (int i = 0; i < count; i++)
            {
                var s = data.Slice(start + i * stride, size);
                result[i] = type switch
                {
                    5121 => s[0],
                    5123 => BitConverter.ToUInt16(s),
                    5125 => checked((int)BitConverter.ToUInt32(s)),
                    _ => throw new InvalidDataException("Unexpected index format in the VRM file.")
                };
            }
            return result;
        }

        void Fill(float[] into, int count, int width, int type, bool normalized, int view, int start, int[] map)
        {
            var data = View(view);
            int size = Size(type);
            int stride = Json.Arr("bufferViews")[view].Int("byteStride", 0);
            if (stride == 0) stride = size * width;
            for (int i = 0; i < count; i++)
            {
                int row = map == null ? i : map[i];
                for (int c = 0; c < width; c++)
                {
                    var s = data.Slice(start + i * stride + c * size, size);
                    into[row * width + c] = type switch
                    {
                        5126 => BitConverter.ToSingle(s),
                        5121 => normalized ? s[0] / 255f : s[0],
                        5123 => normalized ? BitConverter.ToUInt16(s) / 65535f : BitConverter.ToUInt16(s),
                        5120 => normalized ? Math.Max((sbyte)s[0] / 127f, -1f) : (sbyte)s[0],
                        5122 => normalized ? Math.Max(BitConverter.ToInt16(s) / 32767f, -1f) : BitConverter.ToInt16(s),
                        5125 => BitConverter.ToUInt32(s),
                        _ => throw new InvalidDataException("Unexpected number format in the VRM file.")
                    };
                }
            }
        }

        static int Size(int type) => type switch { 5120 => 1, 5121 => 1, 5122 => 2, 5123 => 2, _ => 4 };

        static int Width(string type) => type switch
        {
            "SCALAR" => 1, "VEC2" => 2, "VEC3" => 3, "VEC4" => 4, "MAT4" => 16,
            _ => throw new InvalidDataException("Unexpected accessor type in the VRM file.")
        };
    }

    internal static class JsonHelp
    {
        /// <summary>
        /// Array members as a list. JsonElement indexing is already constant-time, but a missing
        /// property should read as an empty array rather than throw.
        /// </summary>
        public static JsonArray Arr(this JsonElement e, string name)
            => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array
                ? new JsonArray(v) : default;

        public static bool Has(this JsonElement e, string name, out JsonElement value)
        {
            value = default;
            return e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out value) && value.ValueKind != JsonValueKind.Null;
        }

        public static int Int(this JsonElement e, string name, int fallback)
            => e.Has(name, out var v) && v.ValueKind == JsonValueKind.Number ? (int)v.GetDouble() : fallback;

        public static float Num(this JsonElement e, string name, float fallback)
            => e.Has(name, out var v) && v.ValueKind == JsonValueKind.Number ? (float)v.GetDouble() : fallback;

        public static string Str(this JsonElement e, string name)
            => e.Has(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : "";

        public static bool Bool(this JsonElement e, string name)
            => e.Has(name, out var v) && v.ValueKind == JsonValueKind.True;

        public static float[] Nums(this JsonElement e, string name, int width)
        {
            var arr = e.Arr(name);
            if (arr.Count < width) return null;
            var r = new float[arr.Count];
            for (int i = 0; i < r.Length; i++) r[i] = (float)arr[i].GetDouble();
            return r;
        }

        /// <summary>Reads either [x,y,z] or {"x":..,"y":..,"z":..}.</summary>
        public static Vector3 Vec3(this JsonElement e, string name, Vector3 fallback)
        {
            if (!e.Has(name, out var v)) return fallback;
            if (v.ValueKind == JsonValueKind.Array && v.GetArrayLength() >= 3)
                return new Vector3((float)v[0].GetDouble(), (float)v[1].GetDouble(), (float)v[2].GetDouble());
            return v.ValueKind == JsonValueKind.Object ? new Vector3(v.Num("x", 0), v.Num("y", 0), v.Num("z", 0)) : fallback;
        }
    }

    internal readonly struct JsonArray
    {
        readonly JsonElement _e;
        public readonly int Count;
        public JsonArray(JsonElement e) { _e = e; Count = e.GetArrayLength(); }
        public JsonElement this[int i] => _e[i];
        public Enumerator GetEnumerator() => new Enumerator(this);

        public struct Enumerator
        {
            readonly JsonArray _a;
            int _i;
            public Enumerator(JsonArray a) { _a = a; _i = -1; }
            public bool MoveNext() => ++_i < _a.Count;
            public JsonElement Current => _a[_i];
        }
    }
}
