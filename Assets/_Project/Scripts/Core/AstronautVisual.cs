using System.Collections.Generic;
using UnityEngine;

namespace OrbitalSimulator.Core
{
    /// <summary>
    /// Процедурный визуал астронавта в скафандре (Ф8): сегментная модель
    /// ~1.85 м — шлем с золотым визором, рюкзак с баллонами O2, нагрудный
    /// блок RCU со шлангами, руки/ноги с суставами, перчатки и ботинки.
    /// Корень объекта — точка физики астронавта (уровень таза), модель
    /// смещена внутрь на -1.0 м. Анимация — EVA-дрейф: расслабленная поза
    /// с медленным покачиванием конечностей/головы и наклоном корпуса
    /// по ускорению реактивного ранца. Контакта с грунтом у EVA-физики
    /// нет (свободное инерциальное тело), поэтому походки/стойки нет.
    /// </summary>
    public sealed class AstronautVisual : MonoBehaviour
    {
        private Transform torsoPivot;
        private Transform neckPivot;
        private Transform shoulderRight;
        private Transform shoulderLeft;
        private Transform elbowRight;
        private Transform elbowLeft;
        private Transform hipRight;
        private Transform hipLeft;
        private Transform kneeRight;
        private Transform kneeLeft;
        private float time;

        /// <summary>Строит сегментную модель под существующим корнем.</summary>
        public static AstronautVisual Build(Transform root)
        {
            AstronautVisual figure = root.gameObject.AddComponent<AstronautVisual>();
            figure.BuildModel(root);
            return figure;
        }

        private void BuildModel(Transform root)
        {
            Material suit = MaterialLibrary.Get(MaterialKind.PaintedWhite);
            Material grey = MaterialLibrary.Get(MaterialKind.PaintedGrey);
            Material dark = MaterialLibrary.Get(MaterialKind.DarkMetal);
            Material accent = MaterialLibrary.Get(MaterialKind.SignalOrange);
            Material visor = MaterialLibrary.GetTinted(
                MaterialKind.HeatMetal, new Color(1.0f, 0.62f, 0.16f), 1f, "visor");

            // Группа тела: корень = точка физики (таз), фигура от ступней.
            Transform body = Node(root, "Body", new Vector3(0f, -1.0f, 0f), Quaternion.identity);

            // Таз и торс (эллиптическое сечение через масштаб латхе).
            Part(body, MeshBuilders.BeveledBox("EVA pelvis", new Vector3(0.34f, 0.24f, 0.25f), 0.07f),
                suit, new Vector3(0f, 1.02f, 0f));
            torsoPivot = Node(body, "Torso", new Vector3(0f, 1.08f, 0f), Quaternion.identity);
            var torsoProfile = new List<Vector2>
            {
                new Vector2(0.001f, -0.02f), new Vector2(0.155f, 0.0f),
                new Vector2(0.185f, 0.12f), new Vector2(0.178f, 0.28f),
                new Vector2(0.162f, 0.40f), new Vector2(0.118f, 0.48f),
                new Vector2(0.068f, 0.52f), new Vector2(0.001f, 0.54f),
            };
            Part(torsoPivot, MeshBuilders.Lathe("EVA torso", torsoProfile, 18), suit,
                Vector3.zero, new Vector3(1.18f, 1f, 0.78f));

            // Нагрудный блок RCU с кнопками и дисплеем.
            Part(torsoPivot, MeshBuilders.BeveledBox("EVA rcu", new Vector3(0.24f, 0.19f, 0.09f), 0.03f),
                dark, new Vector3(0f, 0.30f, 0.165f));
            Part(torsoPivot, MeshBuilders.BeveledBox("EVA rcu screen", new Vector3(0.13f, 0.07f, 0.012f), 0.005f),
                MaterialLibrary.Get(MaterialKind.GlassDark), new Vector3(-0.03f, 0.335f, 0.215f));
            float[] buttonX = { -0.075f, -0.025f, 0.025f, 0.075f };
            Material[] buttonMats = { accent, grey, suit, accent };
            for (int i = 0; i < buttonX.Length; i++)
            {
                Part(torsoPivot,
                    MeshBuilders.BeveledBox("EVA rcu button", new Vector3(0.032f, 0.032f, 0.016f), 0.006f),
                    buttonMats[i], new Vector3(buttonX[i], 0.255f, 0.214f));
            }

            // Рюкзак: корпус, оранжевая полоса, баллоны O2, антенна.
            Transform pack = Node(torsoPivot, "Backpack", new Vector3(0f, 0.27f, -0.26f), Quaternion.identity);
            Part(pack, MeshBuilders.BeveledBox("EVA backpack", new Vector3(0.44f, 0.58f, 0.25f), 0.05f),
                grey, Vector3.zero);
            Part(pack, MeshBuilders.BeveledBox("EVA backpack stripe", new Vector3(0.455f, 0.055f, 0.262f), 0.02f),
                accent, new Vector3(0f, 0.10f, 0f));
            Mesh tankMesh = MeshBuilders.Lathe("EVA o2 tank", MeshBuilders.CapsuleProfile(0.068f, 0.46f), 14);
            Part(pack, tankMesh, suit, new Vector3(-0.12f, 0.02f, -0.17f));
            Part(pack, tankMesh, suit, new Vector3(0.12f, 0.02f, -0.17f));
            Mesh antennaMesh = MeshBuilders.Lathe("EVA antenna", MeshBuilders.CylinderProfile(0.008f, 0.34f), 6);
            Part(pack, antennaMesh, dark, new Vector3(0.19f, 0.42f, -0.06f),
                Vector3.one, new Vector3(1f, 1f, 1f), Quaternion.Euler(0f, 0f, -12f));

            // Шланги RCU -> рюкзак по обеим сторонам.
            for (int s = -1; s <= 1; s += 2)
            {
                var hosePath = new List<Vector3>
                {
                    new Vector3(s * 0.13f, 0.36f, 0.15f),
                    new Vector3(s * 0.245f, 0.32f, 0.02f),
                    new Vector3(s * 0.245f, 0.30f, -0.20f),
                    new Vector3(s * 0.15f, 0.32f, -0.35f),
                };
                Part(torsoPivot, MeshBuilders.Tube("EVA hose", hosePath, 0.023f, 8), grey, Vector3.zero);
            }

            // Шея и шлем: сфера + выступающий золотой визор спереди.
            neckPivot = Node(torsoPivot, "Neck", new Vector3(0f, 0.50f, 0f), Quaternion.identity);
            Part(neckPivot, MeshBuilders.Lathe("EVA neck ring", MeshBuilders.CylinderProfile(0.095f, 0.09f), 14),
                grey, new Vector3(0f, 0.02f, 0f));
            Transform helmet = Node(neckPivot, "Helmet", new Vector3(0f, 0.115f, 0f), Quaternion.identity);
            Part(helmet, MeshBuilders.Lathe("EVA helmet", MeshBuilders.CapsuleProfile(0.165f, 0.33f), 20),
                suit, Vector3.zero);
            Part(helmet, MeshBuilders.Lathe("EVA visor", MeshBuilders.CapsuleProfile(0.15f, 0.30f), 20),
                visor, new Vector3(0f, 0.005f, 0.055f), new Vector3(0.9f, 0.8f, 0.95f));
            Part(helmet, MeshBuilders.BeveledBox("EVA helmet lamp L", new Vector3(0.045f, 0.045f, 0.06f), 0.015f),
                dark, new Vector3(-0.165f, 0.05f, 0.04f));
            Part(helmet, MeshBuilders.BeveledBox("EVA helmet lamp R", new Vector3(0.045f, 0.045f, 0.06f), 0.015f),
                dark, new Vector3(0.165f, 0.05f, 0.04f));

            // Руки: плечо -> локоть -> предплечье -> перчатка.
            shoulderRight = BuildArm(torsoPivot, 1f, suit, grey, accent);
            shoulderLeft = BuildArm(torsoPivot, -1f, suit, grey, accent);
            elbowRight = FindChild(shoulderRight, "Elbow");
            elbowLeft = FindChild(shoulderLeft, "Elbow");

            // Ноги: бедро -> колено -> голень -> ботинок.
            hipRight = BuildLeg(body, 1f, suit, grey, dark);
            hipLeft = BuildLeg(body, -1f, suit, grey, dark);
            kneeRight = FindChild(hipRight, "Knee");
            kneeLeft = FindChild(hipLeft, "Knee");
        }

        private static Transform BuildArm(Transform torso, float side,
            Material suit, Material grey, Material accent)
        {
            Transform shoulder = Node(torso, side > 0f ? "ShoulderR" : "ShoulderL",
                new Vector3(side * 0.235f, 0.42f, 0f), Quaternion.identity);
            Part(shoulder, MeshBuilders.Lathe("EVA shoulder pad", MeshBuilders.CapsuleProfile(0.088f, 0.17f), 14),
                suit, Vector3.zero);
            Part(shoulder, MeshBuilders.Lathe("EVA upper arm", MeshBuilders.CapsuleProfile(0.062f, 0.30f), 14),
                suit, new Vector3(0f, -0.15f, 0f));
            if (side < 0f)
            {
                // Нашивка-флаг на левом плече.
                Part(shoulder, MeshBuilders.BeveledBox("EVA patch", new Vector3(0.012f, 0.07f, 0.09f), 0.004f),
                    accent, new Vector3(-0.062f, -0.13f, 0.01f));
            }
            Transform elbow = Node(shoulder, "Elbow", new Vector3(0f, -0.30f, 0f), Quaternion.identity);
            Part(elbow, MeshBuilders.Lathe("EVA elbow joint", MeshBuilders.CapsuleProfile(0.058f, 0.11f), 12),
                grey, Vector3.zero);
            Part(elbow, MeshBuilders.Lathe("EVA forearm", MeshBuilders.CapsuleProfile(0.055f, 0.28f), 14),
                suit, new Vector3(0f, -0.14f, 0f));
            Part(elbow, MeshBuilders.Lathe("EVA wrist ring", MeshBuilders.CylinderProfile(0.066f, 0.06f), 12),
                grey, new Vector3(0f, -0.27f, 0f));
            Part(elbow, MeshBuilders.BeveledBox("EVA glove", new Vector3(0.085f, 0.165f, 0.055f), 0.02f),
                grey, new Vector3(0f, -0.36f, 0.005f));
            return shoulder;
        }

        private static Transform BuildLeg(Transform body, float side,
            Material suit, Material grey, Material dark)
        {
            Transform hip = Node(body, side > 0f ? "HipR" : "HipL",
                new Vector3(side * 0.105f, 0.96f, 0f), Quaternion.identity);
            Part(hip, MeshBuilders.Lathe("EVA thigh", MeshBuilders.CapsuleProfile(0.082f, 0.44f), 14),
                suit, new Vector3(0f, -0.22f, 0f));
            Transform knee = Node(hip, "Knee", new Vector3(0f, -0.44f, 0f), Quaternion.identity);
            Part(knee, MeshBuilders.Lathe("EVA knee joint", MeshBuilders.CapsuleProfile(0.068f, 0.13f), 12),
                grey, Vector3.zero);
            Part(knee, MeshBuilders.Lathe("EVA shin", MeshBuilders.CapsuleProfile(0.066f, 0.42f), 14),
                suit, new Vector3(0f, -0.21f, 0f));
            Part(knee, MeshBuilders.BeveledBox("EVA boot", new Vector3(0.115f, 0.10f, 0.27f), 0.03f),
                suit, new Vector3(0f, -0.44f, 0.045f));
            Part(knee, MeshBuilders.BeveledBox("EVA boot sole", new Vector3(0.12f, 0.035f, 0.285f), 0.012f),
                dark, new Vector3(0f, -0.495f, 0.045f));
            return hip;
        }

        /// <summary>
        /// Шаг процедурной анимации дрейфа. <paramref name="thrustLocal"/> —
        /// ускорение ранца в системе корпуса (м/с²); корпус слегка
        /// наклоняется против тяги, конечности качаются от времени.
        /// </summary>
        public void Tick(float deltaTime, Vector3 thrustLocal)
        {
            time += Mathf.Max(deltaTime, 0f);
            float leanPitch = Mathf.Clamp(thrustLocal.z, -2.5f, 2.5f) * 0.09f;
            float leanRoll = Mathf.Clamp(-thrustLocal.x, -2.5f, 2.5f) * 0.09f;
            float t = time;

            torsoPivot.rotation = Quaternion.Euler(
                leanPitch + Mathf.Sin(t * 0.55f) * 0.025f, 0f,
                leanRoll + Mathf.Sin(t * 0.44f + 1.0f) * 0.02f);
            neckPivot.rotation = Quaternion.Euler(
                Mathf.Sin(t * 0.40f) * 0.05f,
                Mathf.Sin(t * 0.31f) * 0.24f,
                Mathf.Sin(t * 0.47f) * 0.04f);

            float armSwingR = Mathf.Sin(t * 0.9f) * 0.055f;
            float armSwingL = Mathf.Sin(t * 0.9f + 0.6f) * 0.055f;
            shoulderRight.rotation = Quaternion.Euler(-0.08f + armSwingR, 0f, 0.20f);
            shoulderLeft.rotation = Quaternion.Euler(-0.08f + armSwingL, 0f, -0.20f);
            elbowRight.rotation = Quaternion.Euler(
                -0.55f + Mathf.Sin(t * 0.9f + 0.7f) * 0.10f, 0f, 0f);
            elbowLeft.rotation = Quaternion.Euler(
                -0.55f + Mathf.Sin(t * 0.9f + 1.3f) * 0.10f, 0f, 0f);

            float legSwingR = Mathf.Sin(t * 0.7f) * 0.045f;
            float legSwingL = Mathf.Sin(t * 0.7f + 0.9f) * 0.045f;
            hipRight.rotation = Quaternion.Euler(0.05f + legSwingR, 0f, 0.045f);
            hipLeft.rotation = Quaternion.Euler(0.05f + legSwingL, 0f, -0.045f);
            kneeRight.rotation = Quaternion.Euler(
                0.30f + Mathf.Sin(t * 0.7f + 1.3f) * 0.055f, 0f, 0f);
            kneeLeft.rotation = Quaternion.Euler(
                0.30f + Mathf.Sin(t * 0.7f + 2.2f) * 0.055f, 0f, 0f);
        }

        private static Transform Node(Transform parent, string name,
            Vector3 localPosition, Quaternion localRotation)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPosition;
            go.transform.localRotation = localRotation;
            return go.transform;
        }

        private static void Part(Transform parent, Mesh mesh, Material material,
            Vector3 localPosition, Vector3 localScale = default,
            Quaternion? localRotation = null)
        {
            var go = new GameObject(mesh.name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPosition;
            if (localScale != Vector3.zero) go.transform.localScale = localScale;
            if (localRotation.HasValue) go.transform.localRotation = localRotation.Value;
            var filter = go.AddComponent<MeshFilter>();
            filter.sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
        }

        private static Transform FindChild(Transform parent, string childName)
        {
            return parent.Find(childName);
        }
    }
}
