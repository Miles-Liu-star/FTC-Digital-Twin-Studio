namespace PhysicsHost.Physics;

internal static class PhysicsSettings
{
    public const int StepMs = 5;
    public const int ControlMs = 20;
    public const int StepsPerControl = ControlMs / StepMs;
    public const int Hz = 1000 / StepMs;
    public const float Dt = StepMs / 1000f;
    public const float Gravity = 9.81f;
    public const float Side = 0.5f;
    public const float Mass = 2f;
    public const float StartZ = 2f;
}
