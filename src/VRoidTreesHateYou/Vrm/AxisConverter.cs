using UnityEngine;

namespace VRoidTreesHateYou.Vrm
{
    /// <summary>
    /// Converts right-handed glTF coordinates to Unity's left-handed ones.
    /// VRM 0.x files (UniVRM 0.x exporter) store the model facing -Z and are converted by
    /// negating Z. VRM 1.0 and plain glTF follow the glTF convention and are converted by
    /// negating X. Either way the model faces +Z in Unity.
    /// </summary>
    public readonly struct AxisConverter
    {
        public readonly bool FlipZ;

        public AxisConverter(bool flipZ) { FlipZ = flipZ; }

        public Vector3 Position(float x, float y, float z)
            => FlipZ ? new Vector3(x, y, -z) : new Vector3(-x, y, z);

        public Vector3 Position(float[] a, int i = 0)
            => Position(a[i], a[i + 1], a[i + 2]);

        public Quaternion Rotation(float x, float y, float z, float w)
            => FlipZ ? new Quaternion(-x, -y, z, w) : new Quaternion(x, -y, -z, w);

        /// <summary>Converts a column-major glTF matrix (16 floats starting at offset).</summary>
        public Matrix4x4 Matrix(float[] m, int offset = 0)
        {
            var r = new Matrix4x4();
            for (int col = 0; col < 4; col++)
                for (int row = 0; row < 4; row++)
                    r[row, col] = m[offset + col * 4 + row];
            // S * M * S, with S the reflection matrix: negate row and column of the flipped axis.
            int axis = FlipZ ? 2 : 0;
            for (int i = 0; i < 4; i++)
            {
                if (i == axis) continue;
                r[axis, i] = -r[axis, i];
                r[i, axis] = -r[i, axis];
            }
            return r;
        }
    }
}
