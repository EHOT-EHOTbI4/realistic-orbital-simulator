using System;
using System.IO;
using UnityEngine;

namespace OrbitalSimulator.Core
{
    /// <summary>
    /// Локальный рельеф стартового района у полюса +Y физики Земли.
    /// Единый источник данных визуала и физики: меш террейна
    /// (<see cref="TerrainView"/>) и контакт с поверхностью берут высоты
    /// из одной карты <c>StreamingAssets/Data/terrain_heightmap.bin</c>
    /// (513×513 float32, 4000×4000 м). Касательные координаты совпадают
    /// с инерциальными X/Z у полюса, высота откладывается вдоль +Y,
    /// поэтому поверхность в инерциальной точке (x, z) — это
    /// (x, R + h(x,z), z), и её радиус согласован с мешем по построению.
    /// </summary>
    public static class TerrainModel
    {
        public const int GridSize = 513;
        public const double ExtentMeters = 4000.0;
        public const double HalfExtent = ExtentMeters * 0.5;

        private const double EarthRadiusMeters = 6_371_000.0;
        private const string StreamingFileName = "terrain_heightmap.bin";
        private const string ResourcePath = "Data/terrain_heightmap";

        private static float[] heights;
        private static bool loadAttempted;

        public static bool IsLoaded => heights != null;

        /// <summary>
        /// Загружает карту один раз. Основной путь — StreamingAssets
        /// (сырой файл без импорта: .bin в Resources плеер не подхватывает,
        /// проверено smoke-прогоном Этапа A). Fallback — Resources/TextAsset.
        /// При отсутствии карты физика мягко работает по сфере планеты.
        /// </summary>
        public static void EnsureLoaded()
        {
            if (loadAttempted) return;
            loadAttempted = true;

            string streamingPath = Path.Combine(
                Application.streamingAssetsPath, "Data", StreamingFileName);
            try
            {
                if (File.Exists(streamingPath))
                {
                    LoadFromBytes(File.ReadAllBytes(streamingPath), GridSize);
                    if (heights != null) return;
                }
            }
            catch (Exception exception)
            {
                Debug.LogWarning($"TerrainModel: streaming heightmap failed: {exception.Message}");
            }

            TextAsset asset = Resources.Load<TextAsset>(ResourcePath);
            if (asset == null)
            {
                Debug.LogWarning("TerrainModel: heightmap not found (StreamingAssets/Data/" +
                                 StreamingFileName + ")");
                return;
            }

            LoadFromBytes(asset.bytes, GridSize);
        }

        /// <summary>Парсит карту высот. Невалидные данные оставляют модель пустой.</summary>
        public static void LoadFromBytes(byte[] bytes, int gridSize)
        {
            if (bytes == null || gridSize < 2 || bytes.Length != gridSize * gridSize * sizeof(float))
            {
                heights = null;
                return;
            }

            var parsed = new float[gridSize * gridSize];
            Buffer.BlockCopy(bytes, 0, parsed, 0, bytes.Length);
            heights = parsed;
            loadAttempted = true;
        }

        /// <summary>Сырые высоты сетки (только для чтения; null, если не загружена).</summary>
        public static float[] Heights => heights;

        /// <summary>
        /// Высота рельефа в касательных координатах (метры). Вне участка —
        /// 0 (поверхность планеты). Билинейная интерполяция по сетке.
        /// </summary>
        public static double HeightAt(double localX, double localZ)
        {
            if (heights == null) return 0.0;
            if (Math.Abs(localX) > HalfExtent || Math.Abs(localZ) > HalfExtent) return 0.0;

            double gx = (localX + HalfExtent) / ExtentMeters * (GridSize - 1);
            double gz = (localZ + HalfExtent) / ExtentMeters * (GridSize - 1);
            int x0 = Math.Min((int)Math.Floor(gx), GridSize - 2);
            int z0 = Math.Min((int)Math.Floor(gz), GridSize - 2);
            x0 = Math.Max(x0, 0);
            z0 = Math.Max(z0, 0);
            double fx = Math.Min(Math.Max(gx - x0, 0.0), 1.0);
            double fz = Math.Min(Math.Max(gz - z0, 0.0), 1.0);

            double h00 = heights[z0 * GridSize + x0];
            double h10 = heights[z0 * GridSize + x0 + 1];
            double h01 = heights[(z0 + 1) * GridSize + x0];
            double h11 = heights[(z0 + 1) * GridSize + x0 + 1];
            double top = h00 + (h10 - h00) * fx;
            double bottom = h01 + (h11 - h01) * fx;
            return top + (bottom - top) * fz;
        }

        /// <summary>
        /// Нормаль поверхности в точке участка (инерциальные оси у полюса:
        /// X — восток в плоскости, Z — юг, Y — вверх). Единичный вектор.
        /// </summary>
        public static DoubleVector3 NormalAt(double localX, double localZ)
        {
            const double epsilon = 2.0;
            double dx = HeightAt(localX + epsilon, localZ) - HeightAt(localX - epsilon, localZ);
            double dz = HeightAt(localX, localZ + epsilon) - HeightAt(localX, localZ - epsilon);
            var normal = new DoubleVector3(-dx / (2.0 * epsilon), 1.0, -dz / (2.0 * epsilon));
            double length = normal.Length;
            return length > 0.0 ? normal / length : new DoubleVector3(0.0, 1.0, 0.0);
        }

        /// <summary>
        /// Радиус поверхности под инерциальной позицией: для Земли в районе
        /// стартового участка — длина вектора (x, R+h, z); везде иначе
        /// (другая планета, вне участка, карта не загружена) — радиус планеты.
        /// </summary>
        public static double SurfaceRadiusAt(FlightEnvironment environment, DoubleVector3 position)
        {
            if (heights == null) return environment.Radius;
            if (Math.Abs(environment.Radius - EarthRadiusMeters) > 1.0) return environment.Radius;
            if (Math.Abs(position.X) > HalfExtent || Math.Abs(position.Z) > HalfExtent)
                return environment.Radius;

            double h = HeightAt(position.X, position.Z);
            var surface = new DoubleVector3(position.X, environment.Radius + h, position.Z);
            return surface.Length;
        }
    }
}
