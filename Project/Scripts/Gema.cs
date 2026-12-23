public class Gema : ScriptBehaviour
{
    public float Spin = 120f;
    public float Bob = 0.25f;
    float _baseY;
    float _phase;

    public override void Start()
    {
        _baseY = Position.Y;
        _phase = Position.X * 0.37f + Position.Z * 0.23f;
    }

    public override void Update(float dt)
    {
        Entity.Rotation *= Quaternion.CreateFromYawPitchRoll(Spin * dt * MathF.PI / 180f, 0, 0);
        var p = Position;
        p.Y = _baseY + MathF.Sin(Time * 2.5f + _phase) * Bob;
        Position = p;
    }
}
