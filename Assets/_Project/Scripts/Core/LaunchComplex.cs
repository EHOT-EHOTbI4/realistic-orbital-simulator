using System;
using System.Collections.Generic;
using UnityEngine;

namespace OrbitalSimulator.Core
{
    /// <summary>
    /// Наземный комплекс стартового района (Этап 5 визуальной переработки):
    /// сервисная башня с рукавом экипажа к командному модулю, четыре
    /// мачты молниезащиты с проводами, здание VAB, топливная ферма,
    /// прожекторы площадки и барьерное ограждение. Всё процедурно из
    /// MeshBuilders поверх TerrainModel (Floating Origin, как террейн),
    /// материалы — MaterialLibrary. Статика: ракету комплекс не держит,
    /// рукав заканчивается с зазором от корпуса и не мешает старту.
    /// </summary>
    public sealed class LaunchComplex : MonoBehaviour
    {
        private OrbitalGame orbitalGame;
        private GameObject root;
        private DoubleVector3 polePhysics;

        private Material concreteMat;
        private Material whitePaintMat;
        private Material greyPaintMat;
        private Material darkMetalMat;
        private Material heatMetalMat;
        private Material glassMat;
        private Material orangeMat;
        private Material lensMat;

        // Анимации Ф9: кабина лифта, качание крюка крана, маяки.
        private Transform elevatorCab;
        private float elevatorTravelTop;
        private Transform cranePivot;
        private readonly List<Beacon> beacons = new List<Beacon>();
        private float animTime;

        private sealed class Beacon
        {
            public Material Material;
            public float Phase;
            public Color BaseColor;
        }

        private static Mesh unitBoxMesh;

        private static Mesh UnitBox =>
            unitBoxMesh ??= MeshBuilders.BeveledBox("UnitBox", Vector3.one, 0.08f, 2, 1f);

        public void Initialize(FlightEnvironment environment, OrbitalGame game)
        {
            orbitalGame = game;
            TerrainModel.EnsureLoaded();
            polePhysics = new DoubleVector3(0.0, environment.Radius, 0.0);

            root = new GameObject("LaunchComplex");
            root.transform.SetParent(transform, false);

            if (!TerrainModel.IsLoaded)
            {
                Debug.LogWarning("LaunchComplex: heightmap missing, complex skipped.");
                return;
            }

            concreteMat = MaterialLibrary.GetTinted(MaterialKind.Concrete,
                new Color(0.96f, 0.96f, 0.94f), 1f, "vab");
            whitePaintMat = MaterialLibrary.Get(MaterialKind.PaintedWhite);
            greyPaintMat = MaterialLibrary.Get(MaterialKind.PaintedGrey);
            darkMetalMat = MaterialLibrary.Get(MaterialKind.DarkMetal);
            heatMetalMat = MaterialLibrary.Get(MaterialKind.HeatMetal);
            glassMat = MaterialLibrary.Get(MaterialKind.GlassDark);
            orangeMat = MaterialLibrary.Get(MaterialKind.SignalOrange);
            lensMat = BuildLensMaterial();

            BuildServiceTower(root);
            BuildLightningMasts(root);
            BuildVab(root);
            BuildFuelFarm(root);
            BuildPadFurniture(root);
        }

        private void Update()
        {
            if (root == null || orbitalGame == null || orbitalGame.OriginController == null) return;
            root.transform.position = orbitalGame.OriginController.WorldToLocalFloat(polePhysics);
            animTime += Time.deltaTime;

            if (elevatorCab != null)
            {
                float k = 0.5f + 0.5f * Mathf.Sin(animTime * 0.30f);
                float smooth = k * k * (3f - 2f * k);
                elevatorCab.localPosition = new Vector3(
                    -2.4f, Mathf.Lerp(2.2f, elevatorTravelTop, smooth), 0f);
            }
            if (cranePivot != null)
            {
                cranePivot.rotation = Quaternion.Euler(
                    0f, 0f, Mathf.Sin(animTime * 0.45f) * 4f);
            }
            for (int i = 0; i < beacons.Count; i++)
            {
                Beacon beacon = beacons[i];
                float blink = BlinkWave(animTime * 0.7f + beacon.Phase);
                beacon.Material.SetColor("_EmissionColor", beacon.BaseColor * (blink * 6f));
                beacon.Material.color = beacon.BaseColor * (0.22f + blink * 0.78f);
            }
        }

        // Двойная вспышка-строб на периоде 1/0.7 с.
        private static float BlinkWave(float phase)
        {
            float p = phase - Mathf.Floor(phase);
            if (p < 0.06f) return 1f;
            return p > 0.13f && p < 0.19f ? 1f : 0f;
        }

        private void AddBeacon(Transform parent, Vector3 localPosition, Color color, float phase)
        {
            var material = new Material(Shader.Find("Standard")) { name = "ROS_Beacon" };
            material.EnableKeyword("_EMISSION");
            material.color = color * 0.25f;
            material.SetColor("_EmissionColor", color * 0.4f);
            AddMeshMesh(parent, "Beacon",
                MeshBuilders.Lathe("Beacon", MeshBuilders.CapsuleProfile(0.13f, 0.26f), 10),
                material, localPosition, Quaternion.identity);
            beacons.Add(new Beacon { Material = material, Phase = phase, BaseColor = color });
        }

        private static float GroundY(double x, double z)
        {
            return (float)TerrainModel.HeightAt(x, z);
        }

        private static Material BuildLensMaterial()
        {
            var shader = Shader.Find("Standard");
            var material = new Material(shader) { name = "ROS_FloodLens" };
            material.color = new Color(0.25f, 0.25f, 0.22f);
            material.EnableKeyword("_EMISSION");
            material.SetColor("_EmissionColor", new Color(1.0f, 0.95f, 0.8f) * 2.0f);
            return material;
        }

        // ------------------------------------------------------------------
        // Сервисная башня с рукавом экипажа
        // ------------------------------------------------------------------

        private void BuildServiceTower(GameObject parent)
        {
            var tower = new GameObject("ServiceTower");
            tower.transform.SetParent(parent.transform, false);
            tower.transform.localPosition = new Vector3(8.6f, GroundY(8.6, -3.0), -3.0f);

            const float half = 1.6f;
            const float levelH = 3f;
            const int levels = 9;
            float top = levelH * levels;

            var corners = new[]
            {
                new Vector3(half, 0f, half),
                new Vector3(-half, 0f, half),
                new Vector3(-half, 0f, -half),
                new Vector3(half, 0f, -half),
            };

            // Ноги, кольца и диагонали фермы.
            for (int c = 0; c < 4; c++)
            {
                Vector3 bottom = corners[c];
                AddBeam(tower.transform, bottom, bottom + new Vector3(0f, top, 0f), 0.3f, greyPaintMat);
            }
            for (int l = 1; l <= levels; l++)
            {
                float y = l * levelH;
                float yBelow = (l - 1) * levelH;
                for (int c = 0; c < 4; c++)
                {
                    int next = (c + 1) % 4;
                    AddBeam(tower.transform,
                        corners[c] + new Vector3(0f, y, 0f),
                        corners[next] + new Vector3(0f, y, 0f), 0.18f, greyPaintMat);
                    Vector3 diagFrom = ((l + c) % 2 == 0 ? corners[c] : corners[next]) +
                                       new Vector3(0f, yBelow, 0f);
                    Vector3 diagTo = ((l + c) % 2 == 0 ? corners[next] : corners[c]) +
                                     new Vector3(0f, y, 0f);
                    AddBeam(tower.transform, diagFrom, diagTo, 0.12f, darkMetalMat);
                }
            }
            // Площадки-террасы.
            for (int l = 3; l <= levels; l += 3)
            {
                AddBox(tower.transform, "TowerDeck", new Vector3(3.8f, 0.18f, 3.8f),
                    darkMetalMat, new Vector3(0f, l * levelH + 0.05f, 0f), Quaternion.identity, 0.05f);
            }

            // Шахта лифта с остеклённой кабиной наверху.
            AddBox(tower.transform, "ElevatorShaft", new Vector3(1.5f, top, 2.2f),
                whitePaintMat, new Vector3(-2.4f, top * 0.5f, 0f), Quaternion.identity, 0.1f);
            elevatorTravelTop = top - 1.4f;
            elevatorCab = AddBox(tower.transform, "ElevatorCab", new Vector3(1.7f, 2.4f, 2.4f),
                glassMat, new Vector3(-2.4f, elevatorTravelTop, 0f), Quaternion.identity, 0.1f).transform;

            // Кран над башней.
            AddBeam(tower.transform, new Vector3(0f, top, 0f), new Vector3(0f, top + 3f, 0f), 0.25f, greyPaintMat);
            AddBeam(tower.transform, new Vector3(-6.5f, top + 2.2f, 0f), new Vector3(0f, top + 2.2f, 0f), 0.18f, greyPaintMat);
            AddBeam(tower.transform, new Vector3(-6.5f, top + 2.2f, 0f), new Vector3(0f, top + 3f, 0f), 0.1f, darkMetalMat);
            AddBeacon(tower.transform, new Vector3(0f, top + 3.22f, 0f),
                new Color(1f, 0.98f, 0.92f), 0.55f);
            // Трос с крюком на пивоте в точке схода стрелы: Ф9 качает
            // пивот вокруг Z, трос и крюк остаются жёстко связаны.
            cranePivot = new GameObject("CraneTrolley").transform;
            cranePivot.transform.SetParent(tower.transform, false);
            cranePivot.transform.localPosition = new Vector3(-6.5f, top + 2.2f, 0f);
            var cable = MeshBuilders.Tube("CraneCable",
                new List<Vector3>
                {
                    Vector3.zero,
                    new Vector3(0f, -5.2f, 0f),
                }, 0.035f, 6, 1f);
            AddMeshMesh(cranePivot.transform, "CraneCable", cable, darkMetalMat, Vector3.zero, Quaternion.identity);
            AddBox(cranePivot.transform, "CraneHook", new Vector3(0.55f, 0.7f, 0.55f),
                orangeMat, new Vector3(0f, -5.6f, 0f), Quaternion.identity, 0.06f);

            // Рукав экипажа к командному модулю (высота окна КМ).
            const float armY = 19.3f;
            AddBox(tower.transform, "CrewArm", new Vector3(4.4f, 0.5f, 1.6f),
                greyPaintMat, new Vector3(-3.6f, armY, 0f), Quaternion.identity, 0.06f);
            AddBox(tower.transform, "CrewRoom", new Vector3(1.6f, 2.1f, 1.8f),
                whitePaintMat, new Vector3(-6.2f, armY, 0f), Quaternion.identity, 0.08f);
            AddBox(tower.transform, "CrewRoomWindow", new Vector3(0.1f, 0.7f, 1.2f),
                glassMat, new Vector3(-7.05f, armY + 0.3f, 0f), Quaternion.identity, 0.03f);
            AddBeam(tower.transform, new Vector3(-1.6f, armY - 2f, 0f),
                new Vector3(-6.2f, armY - 0.3f, 0f), 0.12f, darkMetalMat);

            // Сервисные рукава (Ф15): заправочный к нижнему баку и
            // электрический к средней секции, с диагональными
            // поддерживающими фермами к ногам башни.
            AddBox(tower.transform, "FuelArm", new Vector3(3.2f, 0.42f, 0.9f),
                greyPaintMat, new Vector3(-3.2f, 10.2f, 0.6f), Quaternion.identity, 0.06f);
            AddBeam(tower.transform, new Vector3(-1.6f, 8.6f, 0.6f),
                new Vector3(-4.4f, 10.0f, 0.6f), 0.1f, darkMetalMat);
            AddBox(tower.transform, "FuelArmTip", new Vector3(0.7f, 0.8f, 1.1f),
                orangeMat, new Vector3(-5.1f, 10.2f, 0.6f), Quaternion.identity, 0.05f);
            AddBox(tower.transform, "PowerArm", new Vector3(2.6f, 0.34f, 0.8f),
                greyPaintMat, new Vector3(-2.9f, 24.2f, -0.7f), Quaternion.identity, 0.06f);
            AddBeam(tower.transform, new Vector3(-1.6f, 22.8f, -0.7f),
                new Vector3(-3.9f, 24.0f, -0.7f), 0.09f, darkMetalMat);
            AddBox(tower.transform, "PowerArmTip", new Vector3(0.55f, 0.7f, 1.0f),
                darkMetalMat, new Vector3(-4.5f, 24.2f, -0.7f), Quaternion.identity, 0.05f);

            // Кабели-умбилики от башни к земле у основания ракеты.
            var umbilical = MeshBuilders.Tube("Umbilical",
                new List<Vector3>
                {
                    new Vector3(-1.6f, 14f, 0.5f),
                    new Vector3(-4.2f, 8f, 0.9f),
                    new Vector3(-6.1f, 1.2f, 0.6f),
                }, 0.06f, 8, 1f);
            AddMeshMesh(tower.transform, "Umbilical", umbilical, darkMetalMat, Vector3.zero, Quaternion.identity);
            var umbilical2 = MeshBuilders.Tube("Umbilical2",
                new List<Vector3>
                {
                    new Vector3(-1.6f, 10f, -0.4f),
                    new Vector3(-4.6f, 4.5f, -0.7f),
                    new Vector3(-6.0f, 1.2f, -0.3f),
                }, 0.05f, 8, 1f);
            AddMeshMesh(tower.transform, "Umbilical2", umbilical2, heatMetalMat, Vector3.zero, Quaternion.identity);
        }

        // ------------------------------------------------------------------
        // Мачты молниезащиты
        // ------------------------------------------------------------------

        private void BuildLightningMasts(GameObject parent)
        {
            var spots = new[]
            {
                new Vector2(-27f, -27f),
                new Vector2(27f, -27f),
                new Vector2(27f, 27f),
                new Vector2(-27f, 27f),
            };
            var tops = new Vector3[spots.Length];
            for (int i = 0; i < spots.Length; i++)
            {
                float x = spots[i].x;
                float z = spots[i].y;
                float gy = GroundY(x, z);
                var mast = new GameObject("LightningMast");
                mast.transform.SetParent(parent.transform, false);
                mast.transform.localPosition = new Vector3(x, gy, z);

                var pole = MeshBuilders.Lathe("MastPole",
                    MeshBuilders.CylinderProfile(0.16f, 30f), 10, 2f);
                AddMeshMesh(mast.transform, "MastPole", pole, greyPaintMat,
                    new Vector3(0f, 15f, 0f), Quaternion.identity);
                var tipProfile = new List<Vector2>();
                for (int k = 0; k <= 8; k++)
                {
                    double ang = -Math.PI * 0.5 + Math.PI * k / 8.0;
                    tipProfile.Add(new Vector2((float)(0.28 * Math.Cos(ang)), (float)(0.28 * Math.Sin(ang))));
                }
                var tip = MeshBuilders.Lathe("MastTip", tipProfile, 10, 1f);
                AddMeshMesh(mast.transform, "MastTip", tip, orangeMat,
                    new Vector3(0f, 30.2f, 0f), Quaternion.identity);
                AddBeacon(mast.transform, new Vector3(0f, 30.62f, 0f),
                    new Color(1f, 0.12f, 0.08f), i * 0.27f);
                AddBox(mast.transform, "MastBase", new Vector3(1.4f, 1.0f, 1.4f),
                    concreteMat, new Vector3(0f, 0.5f, 0f), Quaternion.identity, 0.1f);
                tops[i] = new Vector3(x, gy + 30.2f, z);
            }

            // Провода-прогибы между вершинами — только периметр квадрата:
            // диагональ над центром ракета проходила бы навылет.
            for (int i = 0; i < spots.Length; i++)
            {
                int next = (i + 1) % spots.Length;
                AddSagWire(parent.transform, tops[i], tops[next]);
            }
        }

        private static void AddSagWire(Transform parent, Vector3 a, Vector3 b)
        {
            Vector3 mid = (a + b) * 0.5f + new Vector3(0f, -3.0f, 0f);
            var wire = MeshBuilders.Tube("ShieldWire",
                new List<Vector3> { a, mid, b }, 0.035f, 6, 4f);
            AddMeshMesh(parent, "ShieldWire", wire, MaterialLibrary.Get(MaterialKind.DarkMetal),
                Vector3.zero, Quaternion.identity);
        }

        // ------------------------------------------------------------------
        // Здание VAB
        // ------------------------------------------------------------------

        private void BuildVab(GameObject parent)
        {
            var vab = new GameObject("VAB");
            vab.transform.SetParent(parent.transform, false);
            float gy = GroundY(-150.0, 120.0);
            vab.transform.localPosition = new Vector3(-150f, gy, 120f);

            AddBox(vab.transform, "VabHall", new Vector3(72f, 26f, 44f),
                concreteMat, new Vector3(0f, 13f, 0f), Quaternion.identity, 1.2f, 6f);
            AddBox(vab.transform, "VabRoof", new Vector3(75f, 1.2f, 47f),
                greyPaintMat, new Vector3(0f, 26.6f, 0f), Quaternion.identity, 0.2f, 6f);

            // Ворота сборки на восточной грани + сигнальная полоса.
            for (int i = 0; i < 4; i++)
            {
                float z = -16.5f + i * 11f;
                AddBox(vab.transform, "VabDoor", new Vector3(0.5f, 18f, 9f),
                    heatMetalMat, new Vector3(36.2f, 9f, z), Quaternion.identity, 0.08f, 3f);
            }
            AddBox(vab.transform, "VabDoorStripe", new Vector3(0.55f, 1.0f, 44.5f),
                orangeMat, new Vector3(36.2f, 1.2f, 0f), Quaternion.identity, 0.05f, 3f);

            // Полоса остекления под крышей с двух сторон.
            AddBox(vab.transform, "VabWindowsE", new Vector3(0.4f, 2.2f, 60f),
                glassMat, new Vector3(36.15f, 22.5f, 0f), Quaternion.identity, 0.05f, 4f);
            AddBox(vab.transform, "VabWindowsW", new Vector3(0.4f, 2.2f, 60f),
                glassMat, new Vector3(-36.15f, 22.5f, 0f), Quaternion.identity, 0.05f, 4f);

            // Вентиляционные трубы на крыше.
            for (int i = 0; i < 3; i++)
            {
                float x = -20f + i * 20f;
                var vent = MeshBuilders.Lathe("VabVent",
                    MeshBuilders.CylinderProfile(1.1f, 3.2f), 14, 2f);
                AddMeshMesh(vab.transform, "VabVent", vent, darkMetalMat,
                    new Vector3(x, 28.6f, -8f), Quaternion.identity);
            }
        }

        // ------------------------------------------------------------------
        // Топливная ферма
        // ------------------------------------------------------------------

        private void BuildFuelFarm(GameObject parent)
        {
            var farm = new GameObject("FuelFarm");
            farm.transform.SetParent(parent.transform, false);
            float gy = GroundY(-420.0, 210.0);
            farm.transform.localPosition = new Vector3(-420f, gy, 210f);

            Material slabMat = MaterialLibrary.GetTinted(MaterialKind.Concrete,
                Color.white, 1f, "farm_slab");
            AddBox(farm.transform, "FarmSlab", new Vector3(64f, 1.2f, 42f),
                slabMat, new Vector3(0f, -0.35f, 0f), Quaternion.identity, 0.1f, 6f);

            float[] tankX = { -20f, 0f, 20f };
            foreach (float tx in tankX)
            {
                var tankMesh = MeshBuilders.Lathe("FarmTank",
                    MeshBuilders.TankProfile(2.3f, 13f, 1.2f), 24, 2f);
                AddMeshMesh(farm.transform, "FarmTank", tankMesh, whitePaintMat,
                    new Vector3(tx, 2.9f, -6f), Quaternion.Euler(0f, 0f, 90f));
                AddBox(farm.transform, "TankSaddle", new Vector3(1.2f, 2.4f, 4.4f),
                    concreteMat, new Vector3(tx - 3.5f, 1.2f, -6f), Quaternion.identity, 0.08f, 3f);
                AddBox(farm.transform, "TankSaddle", new Vector3(1.2f, 2.4f, 4.4f),
                    concreteMat, new Vector3(tx + 3.5f, 1.2f, -6f), Quaternion.identity, 0.08f, 3f);
            }

            // Сферический бак на опорах.
            var sphereProfile = new List<Vector2>();
            for (int k = 0; k <= 10; k++)
            {
                double ang = -Math.PI * 0.5 + Math.PI * k / 10.0;
                sphereProfile.Add(new Vector2((float)(3.2 * Math.Cos(ang)), (float)(3.2 * Math.Sin(ang))));
            }
            var sphere = MeshBuilders.Lathe("SphereTank", sphereProfile, 24, 3f);
            AddMeshMesh(farm.transform, "SphereTank", sphere, greyPaintMat,
                new Vector3(0f, 5.4f, 12f), Quaternion.identity);
            for (int i = 0; i < 4; i++)
            {
                double a = Math.PI * 0.25 + i * Math.PI * 0.5;
                var top = new Vector3((float)(2.2 * Math.Cos(a)), 3.4f, 12f + (float)(2.2 * Math.Sin(a)));
                var foot = new Vector3((float)(3.4 * Math.Cos(a)), 0f, 12f + (float)(3.4 * Math.Sin(a)));
                AddBeam(farm.transform, foot, top, 0.28f, heatMetalMat);
            }

            // Манифольд и насосная группа.
            var pipe = MeshBuilders.Tube("FarmPipe",
                new List<Vector3>
                {
                    new Vector3(26.5f, 2.9f, -6f),
                    new Vector3(28f, 0.6f, -6f),
                    new Vector3(24f, 0.6f, -16f),
                    new Vector3(18f, 1.4f, -18f),
                }, 0.14f, 10, 1f);
            AddMeshMesh(farm.transform, "FarmPipe", pipe, heatMetalMat, Vector3.zero, Quaternion.identity);
            AddBox(farm.transform, "PumpSkid", new Vector3(6f, 2.2f, 3f),
                greyPaintMat, new Vector3(16f, 1.1f, -18f), Quaternion.identity, 0.1f, 2f);
            AddBox(farm.transform, "PumpMotor", new Vector3(2.2f, 1.6f, 2.2f),
                orangeMat, new Vector3(19.5f, 0.8f, -18f), Quaternion.identity, 0.08f, 2f);
        }

        // ------------------------------------------------------------------
        // Мебель площадки: прожекторы, барьеры, умбиликальная тумба
        // ------------------------------------------------------------------

        private void BuildPadFurniture(GameObject parent)
        {
            var spots = new[] { -21f, 21f };
            foreach (float x in spots)
            {
                foreach (float z in spots)
                {
                    float gy = GroundY(x, z);
                    var poleObj = new GameObject("Floodlight");
                    poleObj.transform.SetParent(parent.transform, false);
                    poleObj.transform.localPosition = new Vector3(x, gy, z);
                    var pole = MeshBuilders.Lathe("FloodPole",
                        MeshBuilders.CylinderProfile(0.11f, 9f), 10, 2f);
                    AddMeshMesh(poleObj.transform, "FloodPole", pole, greyPaintMat,
                        new Vector3(0f, 4.5f, 0f), Quaternion.identity);
                    float yaw = Mathf.Atan2(-x, -z) * Mathf.Rad2Deg;
                    var headRot = Quaternion.Euler(-18f, yaw, 0f);
                    AddBox(poleObj.transform, "FloodHead", new Vector3(1.3f, 0.45f, 0.3f),
                        darkMetalMat, new Vector3(0f, 9.1f, 0f), headRot, 0.05f);
                    AddBox(poleObj.transform, "FloodLens", new Vector3(1.1f, 0.3f, 0.06f),
                        lensMat, new Vector3(0f, 9.1f, 0f) + headRot * new Vector3(0f, 0f, 0.17f),
                        headRot, 0.02f);
                }
            }

            // Барьерное кольцо r=34 с разрывами у дорог.
            for (int k = 0; k < 24; k++)
            {
                double ang = k * Math.PI / 12.0;
                double deg = ang * 180.0 / Math.PI;
                if (AngularDiff(deg, 141.3) < 8.0 || AngularDiff(deg, 87.9) < 8.0) continue;
                float x = (float)(34.0 * Math.Cos(ang));
                float z = (float)(34.0 * Math.Sin(ang));
                var rot = Quaternion.Euler(0f, (float)(-ang * 180.0 / Math.PI - 90.0), 0f);
                AddBox(parent.transform, "Barrier", new Vector3(3.4f, 0.9f, 0.55f),
                    concreteMat, new Vector3(x, GroundY(x, z) + 0.45f, z), rot, 0.08f, 3f);
            }

            // Умбиликальная тумба у основания ракеты.
            var pedestal = new GameObject("UmbilicalPedestal");
            pedestal.transform.SetParent(parent.transform, false);
            pedestal.transform.localPosition = new Vector3(4.2f, GroundY(4.2, 3.2), 3.2f);
            AddBox(pedestal.transform, "PedestalBox", new Vector3(3f, 1.1f, 2f),
                greyPaintMat, new Vector3(0f, 0.55f, 0f), Quaternion.identity, 0.08f, 2f);
            var riser = MeshBuilders.Lathe("UmbilicalRiser",
                MeshBuilders.CylinderProfile(0.14f, 2.4f), 10, 1f);
            AddMeshMesh(pedestal.transform, "UmbilicalRiser", riser, heatMetalMat,
                new Vector3(-1.6f, 1.2f, -0.6f), Quaternion.identity);
        }

        private static double AngularDiff(double a, double b)
        {
            double d = Math.Abs(a - b) % 360.0;
            return d > 180.0 ? 360.0 - d : d;
        }

        // ------------------------------------------------------------------
        // Хелперы мешей
        // ------------------------------------------------------------------

        private static void AddBeam(Transform parent, Vector3 from, Vector3 to, float thickness, Material material)
        {
            Vector3 dir = to - from;
            float length = dir.magnitude;
            if (length < 0.01f) return;
            var holder = new GameObject("Beam");
            holder.transform.SetParent(parent, false);
            holder.transform.localPosition = (from + to) * 0.5f;
            holder.transform.localRotation = Quaternion.FromToRotation(Vector3.up, dir / length);
            holder.transform.localScale = new Vector3(thickness, length, thickness);
            holder.AddComponent<MeshFilter>().sharedMesh = UnitBox;
            holder.AddComponent<MeshRenderer>().sharedMaterial = material;
        }

        private static GameObject AddBox(Transform parent, string name, Vector3 size, Material material,
            Vector3 position, Quaternion rotation, float bevel, float uvMeters = 2f)
        {
            Mesh mesh = MeshBuilders.BeveledBox(name, size, bevel, 2, uvMeters);
            return AddMeshMesh(parent, name, mesh, material, position, rotation);
        }

        private static GameObject AddMeshMesh(Transform parent, string name, Mesh mesh, Material material,
            Vector3 position, Quaternion rotation)
        {
            var holder = new GameObject(name);
            holder.transform.SetParent(parent, false);
            holder.transform.localPosition = position;
            holder.transform.localRotation = rotation;
            holder.transform.localScale = Vector3.one;
            holder.AddComponent<MeshFilter>().sharedMesh = mesh;
            holder.AddComponent<MeshRenderer>().sharedMaterial = material;
            return holder;
        }
    }
}
