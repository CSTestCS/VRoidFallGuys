using System;
using System.Collections.Generic;
using System.Numerics;

namespace VRoidFallGuys.Core
{
    internal enum Bean
    {
        Torso, Chest, Head, Pelvis,
        LeftShoulder, LeftElbow, LeftWrist, LeftHip, LeftKnee, LeftAnkle, LeftBall,
        LeftFinger01A, LeftFinger01B, LeftFinger02A, LeftFinger02B, LeftThumbA, LeftThumbB,
        RightShoulder, RightElbow, RightWrist, RightHip, RightKnee, RightAnkle, RightBall,
        RightFinger01A, RightFinger01B, RightFinger02A, RightFinger02B, RightThumbA, RightThumbB,
        Count
    }

    /// <summary>
    /// The bean's skeleton in its rest pose: joint positions, and the outermost skin points around each joint
    /// (used to know how far off the ground the bean is). Same axes as VrmModel; one unit is one unit of the bean's own mesh.
    /// </summary>
    internal static class BeanRig
    {
        public const float Height = 1.896f;

        internal sealed class Bone
        {
            public readonly Bean Id;
            public readonly Vector3 Rest;
            public readonly Vector3[] Skin;     // relative to Rest
            public Bone(Bean id, float x, float y, float z, float[] skin)
            {
                Id = id; Rest = new Vector3(x, y, z);
                Skin = new Vector3[skin.Length / 3];
                for (int i = 0; i < Skin.Length; i++) Skin[i] = new Vector3(skin[i * 3], skin[i * 3 + 1], skin[i * 3 + 2]);
            }
        }

        public static readonly Bone[] Bones = new Bone[(int)Bean.Count];

        public static readonly Bean[] Needed =
        {
            Bean.Torso, Bean.Chest, Bean.Head, Bean.Pelvis, Bean.LeftShoulder, Bean.LeftElbow, Bean.RightShoulder, Bean.RightElbow,
            Bean.LeftHip, Bean.LeftKnee, Bean.LeftAnkle, Bean.RightHip, Bean.RightKnee, Bean.RightAnkle
        };

        /// <summary>
        /// Matches a skeleton's bone names to bean joints. The game's names carry export leftovers that differ per side
        /// ("Wrist_L_jnt" but "Wrist_R_jnt1", left finger joints 01/02 but right ones 03/04), so only the meaningful part is compared.
        /// Returns bone indices, -1 where missing.
        /// </summary>
        public static int[] Match(IReadOnlyList<string> names)
        {
            var result = new int[(int)Bean.Count];
            Array.Fill(result, -1);

            void Set(Bean id, string prefix, string prefer = null)
            {
                int found = -1;
                for (int i = 0; i < names.Count; i++)
                {
                    if (names[i] == null || !names[i].StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                    if (found < 0 || (prefer != null && names[i].Equals(prefer, StringComparison.OrdinalIgnoreCase))) found = i;
                }
                result[(int)id] = found;
            }

            void Pair(Bean first, string prefix)
            {
                int a = -1, b = -1;
                for (int i = 0; i < names.Count; i++)
                {
                    if (names[i] == null || !names[i].StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                    if (a < 0 || string.CompareOrdinal(names[i], names[a]) < 0) { b = a; a = i; }
                    else if (b < 0 || string.CompareOrdinal(names[i], names[b]) < 0) b = i;
                }
                result[(int)first] = a;
                result[(int)first + 1] = b;
            }

            // the torso exists twice; the main one ignores the squash-and-stretch effect
            Set(Bean.Torso, "Torso_C_jnt", "Torso_C_jnt_NoStrechSquash");
            Set(Bean.Chest, "Chest_C_jnt");
            Set(Bean.Head, "Head_C_jnt");
            Set(Bean.Pelvis, "Pelvis_C_jnt");
            for (int side = 0; side < 2; side++)
            {
                string s = side == 0 ? "_L_jnt" : "_R_jnt";
                int o = side == 0 ? 0 : Bean.RightShoulder - Bean.LeftShoulder;
                Set(Bean.LeftShoulder + o, "Shoulder" + s);
                Set(Bean.LeftElbow + o, "Elbow" + s);
                Set(Bean.LeftWrist + o, "Wrist" + s);
                Set(Bean.LeftHip + o, "Hip" + s);
                Set(Bean.LeftKnee + o, "Knee" + s);
                Set(Bean.LeftAnkle + o, "Ankle" + s);
                Set(Bean.LeftBall + o, "Ball" + s);
                Pair(Bean.LeftFinger01A + o, "Finger01" + s);
                Pair(Bean.LeftFinger02A + o, "Finger02" + s);
                Pair(Bean.LeftThumbA + o, "Thumb" + s);
            }
            return result;
        }

        public static int CountNeeded(int[] match)
        {
            int n = 0;
            foreach (var b in Needed) if (match[(int)b] >= 0) n++;
            return n;
        }

        static BeanRig()
        {
            foreach (var b in Table) Bones[(int)b.Id] = b;
        }

        static Bone[] Table => new[]
        {
            new Bone(Bean.Torso, 0f, 0.6844f, 0f, new[] { -0.491f, -0.054f, 0.043f, -0.469f, 0.051f, 0.172f, -0.414f, -0.052f, 0.298f, -0.407f, 0.054f, 0.297f, -0.294f, -0.066f, -0.34f, -0.292f, 0.058f, -0.35f, 0f, -0.069f, -0.437f, 0f, 0.059f, -0.445f, 0.292f, 0.058f, -0.35f, 0.294f, -0.066f, -0.34f, 0.407f, 0.054f, 0.297f, 0.414f, -0.052f, 0.298f, 0.469f, 0.051f, 0.172f, 0.491f, -0.054f, 0.043f }),
            new Bone(Bean.Chest, 0f, 0.9717f, 0f, new[] { -0.513f, 0.101f, -0.07f, -0.488f, -0.237f, 0.042f, -0.473f, 0.302f, 0.026f, -0.464f, 0.25f, -0.081f, -0.449f, 0.26f, 0.182f, -0.399f, -0.23f, -0.24f, -0.39f, -0.116f, -0.249f, -0.3f, -0.236f, 0.406f, 0f, -0.236f, 0.499f, 0f, -0.106f, -0.439f, 0f, -0.02f, 0.473f, 0f, 0.122f, -0.417f, 0.3f, -0.236f, 0.406f, 0.39f, -0.116f, -0.249f, 0.399f, -0.23f, -0.24f, 0.449f, 0.26f, 0.182f, 0.464f, 0.25f, -0.081f, 0.467f, 0.307f, 0.08f, 0.473f, 0.302f, 0.026f, 0.488f, -0.237f, 0.042f, 0.513f, 0.101f, -0.07f }),
            new Bone(Bean.Head, 0.0000f, 1.0821f, 0.0602f, new[] { -0.464f, 0.191f, -0.101f, -0.372f, 0.092f, -0.314f, -0.36f, -0.005f, 0.258f, -0.296f, 0.714f, -0.063f, -0.289f, 0.641f, -0.241f, -0.248f, -0.077f, 0.344f, -0.214f, 0.647f, 0.254f, 0f, -0.076f, 0.405f, 0f, 0.006f, 0.406f, 0f, 0.114f, -0.467f, 0f, 0.658f, 0.341f, 0f, 0.728f, -0.291f, 0f, 0.816f, 0.011f, 0.214f, 0.647f, 0.254f, 0.248f, -0.077f, 0.344f, 0.289f, 0.641f, -0.241f, 0.296f, 0.714f, -0.063f, 0.36f, -0.005f, 0.258f, 0.372f, 0.092f, -0.314f, 0.464f, 0.191f, -0.101f }),
            new Bone(Bean.Pelvis, 0.0000f, 0.3228f, 0f, new[] { -0.483f, 0.197f, 0.041f, -0.393f, 0.185f, -0.214f, -0.368f, -0.039f, 0.023f, -0.337f, 0.012f, -0.161f, -0.309f, 0.005f, 0.292f, -0.302f, 0.311f, 0.407f, 0f, -0.025f, 0.369f, 0f, 0f, -0.302f, 0f, 0.17f, -0.407f, 0f, 0.33f, 0.501f, 0.043f, -0.122f, 0.042f, 0.302f, 0.311f, 0.407f, 0.309f, 0.005f, 0.292f, 0.337f, 0.012f, -0.161f, 0.368f, -0.039f, 0.023f, 0.393f, 0.185f, -0.214f, 0.483f, 0.197f, 0.041f }),
            new Bone(Bean.LeftShoulder, -0.4874f, 1.1334f, 0.0786f, new[] { -0.359f, 0.006f, -0.127f, -0.355f, -0.055f, -0.135f, -0.352f, -0.106f, -0.114f, -0.349f, -0.143f, -0.071f, -0.295f, 0.094f, 0.002f, -0.284f, 0.068f, 0.11f, -0.276f, 0.029f, 0.153f, -0.27f, -0.019f, 0.173f, -0.269f, -0.116f, 0.149f, -0.054f, -0.057f, -0.143f, -0.05f, -0.113f, -0.121f, -0.041f, -0.165f, -0.02f, -0.034f, -0.16f, 0.043f, -0.031f, 0.06f, -0.116f, -0.03f, -0.136f, 0.085f, -0.029f, -0.058f, 0.125f, -0.028f, 0.009f, -0.142f, -0.027f, 0.107f, 0.012f, -0.008f, 0.055f, 0.097f }),
            new Bone(Bean.LeftElbow, -0.8327f, 1.1197f, 0.0862f, new[] { -0.257f, -0.145f, 0.021f, -0.257f, -0.128f, -0.045f, -0.253f, -0.097f, -0.091f, -0.249f, -0.048f, -0.115f, -0.241f, 0.051f, -0.072f, -0.233f, -0.114f, 0.189f, -0.233f, 0.089f, 0.038f, -0.222f, -0.026f, 0.222f, -0.221f, 0.026f, 0.202f, -0.06f, -0.043f, -0.138f, -0.058f, -0.095f, -0.117f, -0.05f, -0.154f, 0.069f, -0.017f, 0.067f, -0.1f, -0.015f, 0.105f, 0.004f, -0.002f, -0.151f, -0.011f, 0.001f, -0.153f, 0.064f, 0.003f, 0.039f, 0.158f, 0.008f, -0.107f, 0.153f, 0.008f, -0.01f, 0.179f, 0.009f, -0.066f, 0.174f }),
            new Bone(Bean.LeftWrist, -1.0974f, 1.1104f, 0.1532f, new[] { -0.306f, -0.006f, 0.062f, -0.29f, -0.04f, 0.052f, -0.269f, 0.045f, 0.063f, -0.245f, -0.04f, -0.142f, -0.24f, -0.044f, 0.17f, -0.233f, 0.032f, -0.103f, -0.232f, -0.009f, 0.182f, -0.225f, 0.035f, 0.169f, -0.115f, 0.036f, 0.187f, -0.057f, -0.078f, 0.193f, -0.05f, -0.041f, 0.21f, -0.031f, -0.088f, -0.152f, -0.027f, -0.134f, 0.035f, -0.026f, -0.04f, -0.176f, -0.018f, 0.058f, -0.133f, -0.016f, -0.125f, 0.093f, -0.01f, 0.095f, -0.022f, -0.007f, -0.106f, 0.131f, -0.006f, 0.094f, 0.037f, 0.004f, 0.034f, 0.147f, 0.007f, -0.02f, 0.167f }),
            new Bone(Bean.LeftHip, -0.1571f, 0.2441f, 0.0148f, new[] { -0.09f, -0.039f, -0.002f, -0.085f, -0.092f, -0.011f, -0.079f, -0.091f, -0.041f, -0.069f, -0.089f, 0.046f, -0.053f, -0.039f, -0.07f, -0.049f, -0.088f, -0.074f, -0.045f, -0.039f, 0.091f, -0.006f, -0.039f, -0.092f, -0.002f, -0.086f, -0.09f, 0.003f, -0.102f, 0.1f, 0.044f, -0.088f, -0.075f, 0.045f, -0.042f, -0.086f, 0.046f, -0.042f, 0.098f, 0.052f, -0.107f, 0.096f, 0.078f, -0.091f, -0.007f, 0.086f, -0.048f, -0.015f }),
            new Bone(Bean.LeftKnee, -0.1571f, 0.1758f, 0.0546f, new[] { 0.087f, -0.061f, -0.008f }),
            new Bone(Bean.LeftAnkle, -0.1571f, 0.1186f, 0.0128f, new[] { -0.138f, -0.091f, 0.022f, -0.107f, -0.09f, -0.057f, -0.098f, -0.023f, 0.079f, -0.096f, -0.004f, -0.013f, -0.088f, -0.113f, -0.057f, -0.053f, 0f, -0.081f, -0.049f, 0.015f, 0.083f, -0.01f, -0.117f, -0.055f, -0.006f, -0.113f, -0.096f, -0.004f, -0.09f, -0.107f, -0.002f, 0.002f, -0.096f, 0.04f, -0.113f, -0.075f, 0.048f, 0f, -0.077f, 0.052f, -0.09f, -0.084f, 0.076f, -0.112f, 0.032f, 0.082f, 0.002f, 0.072f, 0.099f, -0.089f, 0.035f }),
            new Bone(Bean.LeftBall, -0.1571f, 0.0417f, 0.1094f, new[] { -0.155f, -0.013f, 0.027f, -0.148f, -0.014f, -0.027f, -0.127f, 0.027f, -0.019f, -0.125f, -0.036f, -0.027f, -0.118f, -0.013f, 0.134f, -0.106f, 0.011f, 0.125f, -0.101f, -0.036f, 0.13f, -0.071f, 0.062f, 0.007f, -0.019f, -0.04f, -0.023f, -0.017f, -0.012f, 0.177f, -0.016f, -0.035f, 0.172f, -0.011f, 0.019f, 0.152f, 0.001f, 0.079f, 0.029f, 0.06f, -0.036f, 0.148f, 0.073f, -0.016f, 0.151f, 0.08f, 0.005f, 0.132f, 0.082f, -0.036f, -0.019f, 0.089f, -0.036f, 0.076f, 0.097f, 0.04f, -0.004f, 0.106f, -0.012f, -0.015f, 0.112f, -0.012f, 0.036f }),
            new Bone(Bean.LeftFinger01A, -1.3461f, 1.1155f, 0.2836f, new[] { -0.061f, -0.011f, -0.032f, -0.059f, -0.041f, -0.02f, -0.047f, -0.054f, 0.017f, -0.044f, 0.034f, 0.016f, -0.04f, -0.002f, -0.046f, -0.039f, -0.046f, 0.05f, -0.039f, 0.03f, -0.032f, -0.038f, -0.043f, -0.027f, -0.033f, 0.019f, 0.053f, -0.032f, -0.018f, 0.062f, -0.029f, 0.033f, -0.038f, -0.024f, -0.056f, 0.01f, -0.013f, -0.049f, 0.042f, -0.009f, 0.042f, 0.003f, 0.007f, -0.015f, 0.054f, 0.009f, 0.026f, 0.042f }),
            new Bone(Bean.LeftFinger01B, -1.4050f, 1.1061f, 0.3081f, new[] { -0.059f, 0.005f, -0.005f, -0.052f, 0.014f, -0.015f, -0.048f, -0.03f, -0.008f, -0.048f, -0.011f, -0.024f, -0.044f, 0.002f, 0.038f, -0.039f, -0.033f, -0.018f, -0.034f, -0.031f, 0.031f, -0.033f, 0.011f, 0.042f, -0.028f, 0.025f, -0.03f, -0.026f, -0.015f, 0.045f, -0.019f, -0.034f, -0.031f, -0.019f, -0.034f, 0.035f, -0.013f, -0.002f, -0.05f, -0.009f, -0.042f, -0.001f, -0.001f, -0.038f, 0.028f, -0.001f, 0.039f, -0.002f, 0.002f, 0.032f, -0.049f, 0.009f, 0.026f, 0.033f, 0.013f, -0.011f, 0.04f }),
            new Bone(Bean.LeftFinger02A, -1.3524f, 1.0936f, 0.1035f, new[] { -0.068f, 0.04f, 0.095f, -0.064f, 0.006f, 0.105f, -0.057f, -0.025f, 0.092f, -0.045f, -0.04f, 0.058f, -0.034f, 0.006f, -0.086f, -0.027f, -0.028f, -0.089f, -0.027f, 0.056f, 0.106f, -0.024f, -0.04f, 0.063f, -0.019f, -0.052f, -0.035f, -0.012f, -0.027f, -0.089f, -0.011f, -0.05f, -0.069f, 0.002f, 0.07f, 0.06f, 0.013f, 0.064f, 0.002f, 0.014f, 0.017f, -0.088f }),
            new Bone(Bean.LeftFinger02B, -1.4044f, 1.0823f, 0.1015f, new[] { -0.07f, 0.014f, 0.066f, -0.061f, 0.029f, 0.044f, -0.056f, 0.002f, 0.083f, -0.055f, -0.017f, 0.068f, -0.052f, -0.022f, 0.047f, -0.039f, -0.005f, -0.069f, -0.032f, 0.042f, 0.093f, -0.031f, -0.024f, -0.069f, -0.028f, 0.003f, -0.076f, -0.022f, -0.018f, 0.085f, -0.021f, 0.014f, 0.103f, -0.011f, 0.06f, 0.054f, -0.003f, 0.053f, 0.012f, 0.002f, 0.013f, -0.082f, 0.009f, 0.04f, -0.052f, 0.012f, -0.019f, -0.085f, 0.013f, -0.041f, -0.035f, 0.02f, -0.04f, -0.07f }),
            new Bone(Bean.LeftThumbA, -1.2120f, 1.0750f, 0.3401f, new[] { -0.069f, 0.021f, 0.01f, -0.059f, 0.024f, 0.056f, -0.057f, -0.027f, -0.005f, -0.05f, 0.056f, 0.01f, -0.028f, 0.027f, 0.07f, -0.027f, -0.048f, 0.042f, -0.02f, -0.05f, -0.001f, -0.006f, 0.058f, 0.021f, 0.002f, -0.053f, 0.009f, 0.004f, -0.046f, 0.051f, 0.005f, 0.011f, 0.079f, 0.013f, -0.021f, 0.073f, 0.04f, -0.044f, 0.019f, 0.042f, 0.032f, 0.035f, 0.051f, -0.011f, 0.035f }),
            new Bone(Bean.LeftThumbB, -1.2396f, 1.0640f, 0.3955f, new[] { -0.043f, -0.008f, 0.019f, -0.042f, 0.006f, -0.006f, -0.038f, 0.011f, 0.029f, -0.036f, -0.014f, 0.03f, -0.036f, 0.027f, 0.009f, -0.035f, -0.001f, 0.037f, -0.034f, -0.025f, 0.012f, -0.033f, -0.019f, -0.017f, -0.005f, -0.036f, 0.001f, -0.005f, 0.031f, 0.024f, 0.001f, -0.005f, 0.049f, 0.002f, -0.031f, 0.034f, 0.017f, -0.018f, 0.038f, 0.025f, -0.032f, 0.011f, 0.025f, 0.016f, 0.031f, 0.033f, -0.013f, 0.025f }),
            new Bone(Bean.RightShoulder, 0.4874f, 1.1334f, 0.0786f, new[] { 0.008f, 0.055f, 0.097f, 0.027f, 0.107f, 0.012f, 0.028f, 0.009f, -0.142f, 0.029f, -0.058f, 0.125f, 0.03f, -0.136f, 0.085f, 0.031f, 0.06f, -0.116f, 0.034f, -0.16f, 0.043f, 0.041f, -0.165f, -0.02f, 0.05f, -0.113f, -0.121f, 0.054f, -0.057f, -0.143f, 0.269f, -0.116f, 0.149f, 0.27f, -0.019f, 0.173f, 0.276f, 0.029f, 0.153f, 0.284f, 0.068f, 0.11f, 0.295f, 0.094f, 0.002f, 0.349f, -0.143f, -0.071f, 0.352f, -0.106f, -0.114f, 0.355f, -0.055f, -0.135f, 0.359f, 0.006f, -0.127f }),
            new Bone(Bean.RightElbow, 0.8327f, 1.1197f, 0.0862f, new[] { -0.009f, -0.066f, 0.174f, -0.008f, -0.107f, 0.153f, -0.008f, -0.01f, 0.179f, -0.003f, 0.039f, 0.158f, -0.001f, -0.153f, 0.064f, 0.002f, -0.151f, -0.011f, 0.015f, 0.105f, 0.004f, 0.017f, 0.067f, -0.1f, 0.05f, -0.154f, 0.069f, 0.058f, -0.095f, -0.117f, 0.06f, -0.043f, -0.138f, 0.221f, 0.026f, 0.202f, 0.222f, -0.026f, 0.222f, 0.233f, 0.089f, 0.038f, 0.234f, -0.114f, 0.189f, 0.241f, 0.051f, -0.072f, 0.249f, -0.048f, -0.115f, 0.253f, -0.097f, -0.091f, 0.257f, -0.145f, 0.021f }),
            new Bone(Bean.RightWrist, 1.0974f, 1.1104f, 0.1532f, new[] { -0.007f, -0.02f, 0.167f, -0.004f, 0.034f, 0.147f, 0.006f, 0.094f, 0.037f, 0.007f, -0.106f, 0.131f, 0.01f, 0.095f, -0.022f, 0.016f, -0.125f, 0.093f, 0.018f, 0.058f, -0.133f, 0.026f, -0.04f, -0.176f, 0.027f, -0.134f, 0.035f, 0.031f, -0.088f, -0.152f, 0.05f, -0.041f, 0.21f, 0.057f, -0.078f, 0.193f, 0.115f, 0.036f, 0.187f, 0.225f, 0.035f, 0.169f, 0.232f, -0.009f, 0.182f, 0.233f, 0.032f, -0.103f, 0.24f, -0.044f, 0.17f, 0.245f, -0.04f, -0.142f, 0.269f, 0.045f, 0.063f, 0.29f, -0.04f, 0.052f, 0.306f, -0.006f, 0.062f }),
            new Bone(Bean.RightHip, 0.1571f, 0.2441f, 0.0148f, new[] { -0.086f, -0.048f, -0.015f, -0.078f, -0.091f, -0.007f, -0.052f, -0.107f, 0.096f, -0.046f, -0.042f, 0.098f, -0.045f, -0.042f, -0.086f, -0.044f, -0.088f, -0.075f, -0.003f, -0.102f, 0.1f, 0.002f, -0.086f, -0.09f, 0.006f, -0.039f, -0.092f, 0.045f, -0.039f, 0.091f, 0.049f, -0.088f, -0.074f, 0.053f, -0.039f, -0.07f, 0.069f, -0.089f, 0.046f, 0.079f, -0.091f, -0.041f, 0.085f, -0.092f, -0.011f, 0.09f, -0.039f, -0.002f }),
            new Bone(Bean.RightKnee, 0.1571f, 0.1758f, 0.0546f, new[] { -0.087f, -0.061f, -0.008f }),
            new Bone(Bean.RightAnkle, 0.1571f, 0.1186f, 0.0128f, new[] { -0.099f, -0.089f, 0.035f, -0.082f, 0.002f, 0.072f, -0.076f, -0.112f, 0.032f, -0.052f, -0.09f, -0.084f, -0.048f, 0f, -0.077f, -0.04f, -0.113f, -0.075f, 0.002f, 0.002f, -0.096f, 0.004f, -0.09f, -0.107f, 0.006f, -0.113f, -0.096f, 0.01f, -0.117f, -0.055f, 0.049f, 0.015f, 0.083f, 0.053f, 0f, -0.081f, 0.088f, -0.113f, -0.057f, 0.096f, -0.004f, -0.013f, 0.098f, -0.023f, 0.079f, 0.107f, -0.09f, -0.057f, 0.138f, -0.091f, 0.022f }),
            new Bone(Bean.RightBall, 0.1571f, 0.0417f, 0.1094f, new[] { -0.112f, -0.012f, 0.036f, -0.106f, -0.012f, -0.015f, -0.097f, 0.04f, -0.004f, -0.089f, -0.036f, 0.076f, -0.082f, -0.036f, -0.019f, -0.08f, 0.005f, 0.132f, -0.073f, -0.016f, 0.151f, -0.06f, -0.036f, 0.148f, -0.001f, 0.079f, 0.029f, 0.011f, 0.019f, 0.152f, 0.016f, -0.035f, 0.172f, 0.017f, -0.012f, 0.177f, 0.019f, -0.04f, -0.023f, 0.071f, 0.062f, 0.007f, 0.101f, -0.036f, 0.13f, 0.106f, 0.011f, 0.125f, 0.118f, -0.013f, 0.134f, 0.125f, -0.036f, -0.027f, 0.127f, 0.027f, -0.019f, 0.148f, -0.014f, -0.027f, 0.155f, -0.013f, 0.027f }),
            new Bone(Bean.RightFinger01A, 1.3461f, 1.1155f, 0.2836f, new[] { -0.009f, 0.026f, 0.042f, -0.007f, -0.015f, 0.054f, 0.009f, 0.042f, 0.003f, 0.013f, -0.049f, 0.042f, 0.024f, -0.056f, 0.01f, 0.029f, 0.033f, -0.038f, 0.032f, -0.018f, 0.062f, 0.033f, 0.019f, 0.053f, 0.038f, -0.043f, -0.027f, 0.039f, -0.046f, 0.05f, 0.039f, 0.03f, -0.032f, 0.04f, -0.002f, -0.046f, 0.044f, 0.034f, 0.016f, 0.047f, -0.054f, 0.017f, 0.059f, -0.041f, -0.02f, 0.062f, -0.011f, -0.032f }),
            new Bone(Bean.RightFinger01B, 1.4050f, 1.1061f, 0.3081f, new[] { -0.013f, -0.011f, 0.04f, -0.009f, 0.026f, 0.033f, -0.002f, 0.032f, -0.049f, 0.001f, -0.038f, 0.028f, 0.001f, 0.039f, -0.002f, 0.009f, -0.042f, -0.001f, 0.013f, -0.002f, -0.05f, 0.019f, -0.034f, -0.031f, 0.019f, -0.034f, 0.035f, 0.026f, -0.015f, 0.045f, 0.028f, 0.025f, -0.03f, 0.033f, 0.011f, 0.042f, 0.034f, -0.031f, 0.031f, 0.039f, -0.033f, -0.018f, 0.044f, 0.002f, 0.038f, 0.048f, -0.03f, -0.008f, 0.048f, -0.011f, -0.024f, 0.052f, 0.014f, -0.015f, 0.059f, 0.005f, -0.005f }),
            new Bone(Bean.RightFinger02A, 1.3524f, 1.0936f, 0.1035f, new[] { -0.014f, 0.017f, -0.088f, -0.013f, 0.064f, 0.002f, -0.002f, 0.07f, 0.06f, 0.011f, -0.05f, -0.069f, 0.012f, -0.027f, -0.089f, 0.019f, -0.052f, -0.035f, 0.024f, -0.04f, 0.063f, 0.027f, -0.028f, -0.089f, 0.027f, 0.056f, 0.106f, 0.034f, 0.006f, -0.086f, 0.045f, -0.04f, 0.058f, 0.057f, -0.025f, 0.092f, 0.064f, 0.006f, 0.105f, 0.068f, 0.04f, 0.095f }),
            new Bone(Bean.RightFinger02B, 1.4044f, 1.0823f, 0.1015f, new[] { -0.02f, -0.04f, -0.07f, -0.013f, -0.041f, -0.035f, -0.012f, -0.019f, -0.085f, -0.009f, 0.04f, -0.052f, -0.002f, 0.013f, -0.082f, 0.003f, 0.053f, 0.012f, 0.011f, 0.06f, 0.054f, 0.021f, 0.014f, 0.103f, 0.022f, -0.018f, 0.085f, 0.028f, 0.003f, -0.076f, 0.031f, -0.024f, -0.069f, 0.032f, 0.042f, 0.093f, 0.039f, -0.005f, -0.069f, 0.052f, -0.022f, 0.047f, 0.055f, -0.017f, 0.068f, 0.056f, 0.002f, 0.083f, 0.061f, 0.029f, 0.044f, 0.07f, 0.014f, 0.066f }),
            new Bone(Bean.RightThumbA, 1.2120f, 1.0750f, 0.3401f, new[] { -0.051f, -0.011f, 0.035f, -0.042f, 0.032f, 0.035f, -0.04f, -0.044f, 0.019f, -0.013f, -0.021f, 0.073f, -0.005f, 0.011f, 0.079f, -0.004f, -0.046f, 0.051f, -0.002f, -0.053f, 0.009f, 0.006f, 0.058f, 0.021f, 0.02f, -0.05f, -0.001f, 0.027f, -0.048f, 0.042f, 0.028f, 0.027f, 0.07f, 0.05f, 0.056f, 0.01f, 0.057f, -0.027f, -0.005f, 0.059f, 0.024f, 0.056f, 0.069f, 0.021f, 0.01f }),
            new Bone(Bean.RightThumbB, 1.2396f, 1.0640f, 0.3955f, new[] { -0.033f, -0.013f, 0.025f, -0.025f, -0.032f, 0.011f, -0.025f, 0.016f, 0.031f, -0.017f, -0.018f, 0.038f, -0.002f, -0.031f, 0.034f, -0.001f, -0.005f, 0.049f, 0.005f, -0.036f, 0.001f, 0.005f, 0.031f, 0.024f, 0.033f, -0.019f, -0.017f, 0.034f, -0.025f, 0.012f, 0.035f, -0.001f, 0.037f, 0.036f, -0.014f, 0.03f, 0.036f, 0.027f, 0.009f, 0.038f, 0.011f, 0.029f, 0.042f, 0.006f, -0.006f, 0.043f, -0.008f, 0.019f }),
        };
    }
}
