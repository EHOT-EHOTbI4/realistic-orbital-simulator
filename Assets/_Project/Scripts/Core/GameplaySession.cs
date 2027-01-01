using System;

namespace OrbitalSimulator.Core
{
    public enum GameplayMode
    {
        RocketInterior,
        RocketExterior,
        Eva
    }

    /// <summary>
    /// Состояние сессии полёта и инерциальное состояние астронавта в EVA.
    /// Астронавт хранится как независимое тело в инерциальной системе
    /// координат центрального тела (double-precision): у него собственные
    /// позиция и скорость, он интегрируется той же гравитацией и сопротивлением
    /// атмосферы, что и ракета, и не «привязан» к локальным осям ракеты.
    /// Ракета при этом продолжает лететь своим обычным интегратором —
    /// выход в EVA больше не замораживает корабль.
    /// Величины <see cref="EvaOffset"/> и <see cref="EvaVelocity"/> — относительные
    /// (астронавт минус ракета), именно они нужны для HUD и гейта стыковки.
    /// </summary>
    public sealed class GameplaySession
    {
        /// <summary>Максимальное расстояние до ракеты для стыковки, м.</summary>
        public const double DockingRadius = 5.0;

        /// <summary>
        /// Максимальная относительная скорость для безопасной стыковки, м/с.
        /// Стыковка на скорости быстрее этого запрещена физически, а не только
        /// по расстоянию: касание на большой относительной скорости — авария.
        /// </summary>
        public const double MaximumDockingRelativeSpeed = 0.5;

        /// <summary>Предел относительной скорости ранца, м/с.</summary>
        public const double MaximumEvaSpeed = 20.0;

        /// <summary>
        /// Баллистический коэффициент скафандра Cd*A/m, м^2/кг
        /// (оценка: Cd~1, площадь ~0.6 м^2, масса ~100 кг с ранцем).
        /// </summary>
        public const double EvaBallisticCoefficient = 0.006;

        private DoubleVector3 rocketPosition = DoubleVector3.Zero;
        private DoubleVector3 rocketVelocity = DoubleVector3.Zero;

        public GameplayMode Mode { get; private set; } = GameplayMode.RocketInterior;

        /// <summary>Инерциальная позиция астронавта (double, метры).</summary>
        public DoubleVector3 AstronautPosition { get; private set; } = DoubleVector3.Zero;

        /// <summary>Инерциальная скорость астронавта (double, м/с).</summary>
        public DoubleVector3 AstronautVelocity { get; private set; } = DoubleVector3.Zero;

        /// <summary>Последняя синхронизированная позиция ракеты (double, метры).</summary>
        public DoubleVector3 RocketPosition => rocketPosition;

        /// <summary>Последняя синхронизированная скорость ракеты (double, м/с).</summary>
        public DoubleVector3 RocketVelocity => rocketVelocity;

        /// <summary>Смещение астронавта относительно ракеты, м (инерциальные оси).</summary>
        public DoubleVector3 EvaOffset => AstronautPosition - rocketPosition;

        /// <summary>Относительная скорость астронавта относительно ракеты, м/с.</summary>
        public DoubleVector3 EvaVelocity => AstronautVelocity - rocketVelocity;

        /// <summary>
        /// Стыковка разрешена только рядом с ракетой и при малой относительной
        /// скорости. Гейта ориентации нет: у астронавта пока нет собственной
        /// ориентационной модели с управлением, визуально он удерживается
        /// в ориентации ракеты — вводить невыполнимый гейт нельзя.
        /// </summary>
        public bool CanDock => Mode == GameplayMode.Eva &&
            EvaOffset.Length <= DockingRadius &&
            EvaVelocity.Length <= MaximumDockingRelativeSpeed;

        /// <summary>
        /// Совместимая перегрузка без состояния ракеты: ракета считается
        /// находящейся в начале инерциальной системы и неподвижной.
        /// Основной путь игры — перегрузка с состоянием ракеты ниже.
        /// </summary>
        public bool Undock(bool allowed)
            => Undock(allowed, DoubleVector3.Zero, DoubleVector3.Zero, DoubleQuaternion.Identity);

        /// <summary>
        /// Выход наружу из состояния летящей ракеты: астронавт получает
        /// нулевую относительную скорость (ту же скорость, что у ракеты)
        /// и начальное смещение 4 м вдоль локальной оси +X корпуса.
        /// </summary>
        public bool Undock(
            bool allowed,
            DoubleVector3 rocketStatePosition,
            DoubleVector3 rocketStateVelocity,
            DoubleQuaternion rocketOrientation)
        {
            if (!allowed || Mode == GameplayMode.Eva) return false;
            if (!IsFiniteVector(rocketStatePosition) || !IsFiniteVector(rocketStateVelocity))
                throw new ArgumentException("Rocket state for EVA undocking must be finite.");

            SyncRocketState(rocketStatePosition, rocketStateVelocity);
            AstronautPosition = rocketStatePosition +
                rocketOrientation.Rotate(new DoubleVector3(4.0, 0.0, 0.0));
            AstronautVelocity = rocketStateVelocity;
            Mode = GameplayMode.Eva;
            return true;
        }

        /// <summary>Обновляет последнее известное состояние ракеты для относительных величин.</summary>
        public void SyncRocketState(DoubleVector3 position, DoubleVector3 velocity)
        {
            if (!IsFiniteVector(position) || !IsFiniteVector(velocity))
                throw new ArgumentException("Rocket state must be finite.");
            rocketPosition = position;
            rocketVelocity = velocity;
        }

        public bool Dock()
        {
            if (!CanDock) return false;
            Mode = GameplayMode.RocketInterior;
            AstronautPosition = rocketPosition;
            AstronautVelocity = rocketVelocity;
            return true;
        }

        public void ToggleInteriorExterior()
        {
            if (Mode == GameplayMode.RocketInterior)
                Mode = GameplayMode.RocketExterior;
            else if (Mode == GameplayMode.RocketExterior)
                Mode = GameplayMode.RocketInterior;
        }

        /// <summary>
        /// Основной шаг EVA в подшаге игрового цикла: RK4-интеграция астронавта
        /// под гравитацией центрального тела и сопротивлением вращающейся
        /// атмосферы плюс постоянное инерциальное ускорение ранца.
        /// Состояние ракеты передаётся явным параметром каждого шага
        /// (<paramref name="rocketState"/> — состояние после подшага ракеты):
        /// так относительные величины никогда не опираются на устаревшее
        /// сохранённое состояние. Приливная разница гравитации между ракетой
        /// и астронавтом возникает сама, без искусственных относительных сил.
        /// После интеграции относительная скорость демпфируется относительно
        /// скорости ракеты из <paramref name="rocketState"/> и ограничивается
        /// пределом ранца — это модель трансляционной стабилизации ранца
        /// (аналог удержания относительной позиции), а не сопротивления среды.
        /// </summary>
        public void AdvanceEva(
            FlightEnvironment environment,
            OrbitalState rocketState,
            DoubleVector3 jetpackAccelerationInertial,
            double deltaTime)
        {
            if (deltaTime < 0.0 || double.IsNaN(deltaTime) || double.IsInfinity(deltaTime))
                throw new ArgumentOutOfRangeException(nameof(deltaTime));
            if (!IsFiniteVector(jetpackAccelerationInertial))
                throw new ArgumentException("Jetpack acceleration must be finite.", nameof(jetpackAccelerationInertial));
            if (!IsFiniteVector(rocketState.Position) || !IsFiniteVector(rocketState.Velocity))
                throw new ArgumentException("Rocket state for EVA step must be finite.", nameof(rocketState));
            if (Mode != GameplayMode.Eva || deltaTime == 0.0) return;

            SyncRocketState(rocketState.Position, rocketState.Velocity);
            IntegrateInertial(environment, jetpackAccelerationInertial, deltaTime);
            ApplyRelativeSpeedLimit(deltaTime, rocketState.Velocity);
            ConstrainToSurface(environment);
        }

        /// <summary>
        /// Совместимый шаг без окружения: только ранец и демпфирование
        /// относительной скорости, без гравитации. Основной путь игры —
        /// <see cref="AdvanceEva"/> с окружением полёта.
        /// Ускорение трактуется как инерциальное.
        /// </summary>
        public void MoveEva(DoubleVector3 acceleration, double deltaTime)
        {
            if (deltaTime < 0.0 || double.IsNaN(deltaTime) || double.IsInfinity(deltaTime))
                throw new ArgumentOutOfRangeException(nameof(deltaTime));
            if (!IsFiniteVector(acceleration))
                throw new ArgumentException("Acceleration must be finite.", nameof(acceleration));
            if (Mode != GameplayMode.Eva || deltaTime == 0.0) return;

            AstronautVelocity += acceleration * deltaTime;
            ApplyRelativeSpeedLimit(deltaTime, rocketVelocity);
            AstronautPosition += AstronautVelocity * deltaTime;
        }

        public void Reset()
        {
            Mode = GameplayMode.RocketInterior;
            rocketPosition = DoubleVector3.Zero;
            rocketVelocity = DoubleVector3.Zero;
            AstronautPosition = DoubleVector3.Zero;
            AstronautVelocity = DoubleVector3.Zero;
        }

        private void IntegrateInertial(
            FlightEnvironment environment,
            DoubleVector3 jetpackAcceleration,
            double step)
        {
            var state = new OrbitalState(AstronautPosition, AstronautVelocity);
            OrbitalState k1 = Derivative(state, environment, jetpackAcceleration);
            OrbitalState k2 = Derivative(Advance(state, k1, step * 0.5), environment, jetpackAcceleration);
            OrbitalState k3 = Derivative(Advance(state, k2, step * 0.5), environment, jetpackAcceleration);
            OrbitalState k4 = Derivative(Advance(state, k3, step), environment, jetpackAcceleration);

            AstronautPosition = state.Position + (step / 6.0) *
                (k1.Position + 2.0 * k2.Position + 2.0 * k3.Position + k4.Position);
            AstronautVelocity = state.Velocity + (step / 6.0) *
                (k1.Velocity + 2.0 * k2.Velocity + 2.0 * k3.Velocity + k4.Velocity);
        }

        private static OrbitalState Derivative(
            OrbitalState state,
            FlightEnvironment environment,
            DoubleVector3 jetpackAcceleration)
            => new OrbitalState(
                state.Velocity,
                environment.GravityAcceleration(state.Position) +
                environment.DragAcceleration(
                    state.Position, state.Velocity, EvaBallisticCoefficient) +
                jetpackAcceleration);

        private static OrbitalState Advance(
            OrbitalState state, OrbitalState derivative, double step)
            => new OrbitalState(
                state.Position + derivative.Position * step,
                state.Velocity + derivative.Velocity * step);

        /// <summary>
        /// Демпфирует относительную скорость ранцем и ограничивает её пределом.
        /// Работает только с относительной составляющей: инерциальная скорость
        /// ракеты не изменяется и не «съедается» ограничением.
        /// </summary>
        private void ApplyRelativeSpeedLimit(double deltaTime, DoubleVector3 referenceVelocity)
        {
            DoubleVector3 relative = (AstronautVelocity - referenceVelocity) *
                Math.Exp(-0.8 * deltaTime);
            double speed = relative.Length;
            if (speed > MaximumEvaSpeed)
                relative *= MaximumEvaSpeed / speed;
            AstronautVelocity = referenceVelocity + relative;
        }

        private void ConstrainToSurface(FlightEnvironment environment)
        {
            double radius = AstronautPosition.Length;
            if (radius <= 0.0) return;

            // У стартового района — поверхность с рельефом, иначе сфера планеты.
            double surfaceRadius = TerrainModel.SurfaceRadiusAt(environment, AstronautPosition);
            if (radius >= surfaceRadius) return;

            DoubleVector3 radial = AstronautPosition / radius;
            AstronautPosition = radial * (surfaceRadius + 0.001);
            double radialSpeed = DoubleVector3.Dot(AstronautVelocity, radial);
            if (radialSpeed < 0.0)
                AstronautVelocity -= radial * radialSpeed;
        }

        private static bool IsFiniteVector(DoubleVector3 value)
            => IsFinite(value.X) && IsFinite(value.Y) && IsFinite(value.Z);

        private static bool IsFinite(double value)
            => !double.IsNaN(value) && !double.IsInfinity(value);
    }
}
