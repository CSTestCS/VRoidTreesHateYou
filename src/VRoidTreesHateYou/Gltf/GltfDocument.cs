using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace VRoidTreesHateYou.Gltf
{
    /// <summary>
    /// A parsed glTF 2.0 binary (.glb / .vrm) file: the JSON tree plus the binary chunk, with
    /// accessor decoding. Has no Unity dependency so it can be unit tested outside the game.
    /// </summary>
    public sealed class GltfDocument
    {
        public Dictionary<string, object> Root { get; }
        public byte[] Bin { get; }

        public List<object> Nodes => J.Arr(Root, "nodes") ?? new List<object>();
        public List<object> Meshes => J.Arr(Root, "meshes") ?? new List<object>();
        public List<object> Skins => J.Arr(Root, "skins") ?? new List<object>();
        public List<object> Materials => J.Arr(Root, "materials") ?? new List<object>();
        public List<object> Textures => J.Arr(Root, "textures") ?? new List<object>();
        public List<object> Images => J.Arr(Root, "images") ?? new List<object>();
        public List<object> Samplers => J.Arr(Root, "samplers") ?? new List<object>();
        public Dictionary<string, object> Extensions => J.Obj(Root, "extensions");

        private GltfDocument(Dictionary<string, object> root, byte[] bin)
        {
            Root = root;
            Bin = bin;
        }

        public static GltfDocument Load(string path) => Parse(File.ReadAllBytes(path));

        public static GltfDocument Parse(byte[] data)
        {
            if (data.Length < 20) throw new InvalidDataException("File is too small to be a VRM/GLB file.");
            uint magic = BitConverter.ToUInt32(data, 0);
            if (magic != 0x46546C67) throw new InvalidDataException("Not a binary glTF file (VRM files are GLB). Export your avatar from VRoid Studio as .vrm.");
            uint version = BitConverter.ToUInt32(data, 4);
            if (version != 2) throw new InvalidDataException("Unsupported glTF version " + version);
            int length = (int)Math.Min(BitConverter.ToUInt32(data, 8), (uint)data.Length);

            string json = null;
            byte[] bin = null;
            int offset = 12;
            while (offset + 8 <= length)
            {
                int chunkLength = (int)BitConverter.ToUInt32(data, offset);
                uint chunkType = BitConverter.ToUInt32(data, offset + 4);
                offset += 8;
                if (offset + chunkLength > length) throw new InvalidDataException("Truncated GLB chunk.");
                if (chunkType == 0x4E4F534A) json = Encoding.UTF8.GetString(data, offset, chunkLength);
                else if (chunkType == 0x004E4942 && bin == null)
                {
                    bin = new byte[chunkLength];
                    Buffer.BlockCopy(data, offset, bin, 0, chunkLength);
                }
                offset += chunkLength;
                offset = (offset + 3) & ~3;
            }
            if (json == null) throw new InvalidDataException("GLB has no JSON chunk.");
            var root = Json.Parse(json) as Dictionary<string, object>;
            if (root == null) throw new InvalidDataException("GLB JSON is not an object.");
            return new GltfDocument(root, bin ?? new byte[0]);
        }

        // ---------------------------------------------------------------- buffers

        /// <summary>Returns a copy of the bytes of a bufferView (used for embedded images).</summary>
        public byte[] GetBufferViewBytes(int bufferViewIndex)
        {
            var bv = GetBufferView(bufferViewIndex);
            int off = J.Int(bv, "byteOffset", 0);
            int len = J.Int(bv, "byteLength", 0);
            var r = new byte[len];
            Buffer.BlockCopy(Bin, off, r, 0, len);
            return r;
        }

        private Dictionary<string, object> GetBufferView(int index)
        {
            var views = J.Arr(Root, "bufferViews");
            if (views == null || index < 0 || index >= views.Count) throw new InvalidDataException("Bad bufferView index " + index);
            var bv = views[index] as Dictionary<string, object>;
            int buffer = J.Int(bv, "buffer", 0);
            if (buffer != 0) throw new InvalidDataException("External glTF buffers are not supported; use a .vrm/.glb file.");
            return bv;
        }

        public byte[] GetImageBytes(int imageIndex)
        {
            var img = Images[imageIndex];
            int bv = J.Int(img, "bufferView", -1);
            if (bv < 0) return null; // external URI images are not supported in a .vrm
            return GetBufferViewBytes(bv);
        }

        // ---------------------------------------------------------------- accessors

        public static int ComponentCount(string type)
        {
            switch (type)
            {
                case "SCALAR": return 1;
                case "VEC2": return 2;
                case "VEC3": return 3;
                case "VEC4": return 4;
                case "MAT2": return 4;
                case "MAT3": return 9;
                case "MAT4": return 16;
                default: throw new InvalidDataException("Unknown accessor type " + type);
            }
        }

        private static int ComponentSize(int componentType)
        {
            switch (componentType)
            {
                case 5120: case 5121: return 1;
                case 5122: case 5123: return 2;
                case 5125: case 5126: return 4;
                default: throw new InvalidDataException("Unknown component type " + componentType);
            }
        }

        private double ReadComponent(int componentType, bool normalized, int byteOffset)
        {
            switch (componentType)
            {
                case 5126: return BitConverter.ToSingle(Bin, byteOffset);
                case 5121: { byte v = Bin[byteOffset]; return normalized ? v / 255.0 : v; }
                case 5120: { sbyte v = unchecked((sbyte)Bin[byteOffset]); return normalized ? Math.Max(v / 127.0, -1.0) : v; }
                case 5123: { ushort v = BitConverter.ToUInt16(Bin, byteOffset); return normalized ? v / 65535.0 : v; }
                case 5122: { short v = BitConverter.ToInt16(Bin, byteOffset); return normalized ? Math.Max(v / 32767.0, -1.0) : v; }
                case 5125: return BitConverter.ToUInt32(Bin, byteOffset);
                default: throw new InvalidDataException("Unknown component type " + componentType);
            }
        }

        public int AccessorCount(int accessorIndex)
            => J.Int(J.Arr(Root, "accessors")[accessorIndex], "count", 0);

        /// <summary>
        /// Decodes an accessor to a flat float array (count * components), honouring
        /// byteStride, normalization and sparse substitution.
        /// </summary>
        public float[] ReadFloats(int accessorIndex, out int components)
        {
            var accessors = J.Arr(Root, "accessors");
            if (accessors == null || accessorIndex < 0 || accessorIndex >= accessors.Count)
                throw new InvalidDataException("Bad accessor index " + accessorIndex);
            var acc = accessors[accessorIndex] as Dictionary<string, object>;
            int count = J.Int(acc, "count", 0);
            int componentType = J.Int(acc, "componentType", 5126);
            bool normalized = J.Bool(acc, "normalized");
            components = ComponentCount(J.Str(acc, "type", "SCALAR"));
            var result = new float[count * components];

            int bvIndex = J.Int(acc, "bufferView", -1);
            if (bvIndex >= 0)
            {
                var bv = GetBufferView(bvIndex);
                int compSize = ComponentSize(componentType);
                int baseOffset = J.Int(bv, "byteOffset", 0) + J.Int(acc, "byteOffset", 0);
                int stride = J.Int(bv, "byteStride", 0);
                if (stride <= 0) stride = compSize * components;
                for (int i = 0; i < count; i++)
                {
                    int o = baseOffset + i * stride;
                    for (int c = 0; c < components; c++)
                        result[i * components + c] = (float)ReadComponent(componentType, normalized, o + c * compSize);
                }
            }

            var sparse = J.Obj(acc, "sparse");
            if (sparse != null)
            {
                int sCount = J.Int(sparse, "count", 0);
                var idx = J.Obj(sparse, "indices");
                var val = J.Obj(sparse, "values");
                var idxBv = GetBufferView(J.Int(idx, "bufferView"));
                var valBv = GetBufferView(J.Int(val, "bufferView"));
                int idxType = J.Int(idx, "componentType", 5125);
                int idxOff = J.Int(idxBv, "byteOffset", 0) + J.Int(idx, "byteOffset", 0);
                int valOff = J.Int(valBv, "byteOffset", 0) + J.Int(val, "byteOffset", 0);
                int idxSize = ComponentSize(idxType);
                int valSize = ComponentSize(componentType);
                for (int i = 0; i < sCount; i++)
                {
                    int target = (int)ReadComponent(idxType, false, idxOff + i * idxSize);
                    for (int c = 0; c < components; c++)
                        result[target * components + c] = (float)ReadComponent(componentType, normalized, valOff + (i * components + c) * valSize);
                }
            }
            return result;
        }

        public int[] ReadInts(int accessorIndex)
        {
            var f = ReadFloats(accessorIndex, out _);
            var r = new int[f.Length];
            for (int i = 0; i < f.Length; i++) r[i] = (int)f[i];
            return r;
        }

        // ---------------------------------------------------------------- VRM

        /// <summary>0 for VRM 0.x, 1 for VRM 1.0, -1 when the file has no VRM extension.</summary>
        public int VrmMajorVersion
        {
            get
            {
                if (J.Has(Extensions, "VRMC_vrm")) return 1;
                if (J.Has(Extensions, "VRM")) return 0;
                return -1;
            }
        }

        /// <summary>
        /// The humanoid bone map of the VRM, as VRM bone name (e.g. "leftUpperArm") to node index.
        /// </summary>
        public Dictionary<string, int> GetHumanBones()
        {
            var map = new Dictionary<string, int>();
            if (VrmMajorVersion == 1)
            {
                var bones = J.Obj(J.Obj(J.Obj(Extensions, "VRMC_vrm"), "humanoid"), "humanBones");
                if (bones != null)
                    foreach (var kv in bones)
                    {
                        int node = J.Int(kv.Value, "node", -1);
                        if (node >= 0) map[kv.Key] = node;
                    }
            }
            else if (VrmMajorVersion == 0)
            {
                foreach (var b in J.Objects(J.Arr(J.Obj(J.Obj(Extensions, "VRM"), "humanoid"), "humanBones")))
                {
                    string name = J.Str(b, "bone");
                    int node = J.Int(b, "node", -1);
                    if (name != null && node >= 0) map[name] = node;
                }
            }
            return map;
        }

        /// <summary>Title / author of the avatar, for logging.</summary>
        public string DescribeMeta()
        {
            if (VrmMajorVersion == 1)
            {
                var meta = J.Obj(J.Obj(Extensions, "VRMC_vrm"), "meta");
                var authors = J.Arr(meta, "authors");
                return $"\"{J.Str(meta, "name", "?")}\" by {(authors != null && authors.Count > 0 ? authors[0] : "?")} (VRM 1.0)";
            }
            if (VrmMajorVersion == 0)
            {
                var meta = J.Obj(J.Obj(Extensions, "VRM"), "meta");
                return $"\"{J.Str(meta, "title", "?")}\" by {J.Str(meta, "author", "?")} (VRM 0.x)";
            }
            return "(plain glTF, no VRM metadata)";
        }

        /// <summary>Parent node index for every node (-1 for scene roots).</summary>
        public int[] ComputeParents()
        {
            var nodes = Nodes;
            var parents = new int[nodes.Count];
            for (int i = 0; i < parents.Length; i++) parents[i] = -1;
            for (int i = 0; i < nodes.Count; i++)
            {
                var children = J.Arr(nodes[i], "children");
                if (children == null) continue;
                foreach (var c in children)
                    if (c is double d && (int)d >= 0 && (int)d < parents.Length) parents[(int)d] = i;
            }
            return parents;
        }
    }
}
