public class ParkourGame : ScriptBehaviour
{
    public float TimeLimit = 0f;
    public int MaxFalls = 0;

    float _time;
    int _falls;
    int _checkpointIndex;
    bool _running;
    bool _finished;
    Vector3 _spawnPoint;
    Vector3 _lastCheckpoint;
    int _cpTotal;
    ParkourController _pc;

    public override void Start()
    {
        Input.Bind("restart", "key:R");
        _pc = Find("Player")?.GetComponent<ParkourController>();
        _spawnPoint = Find("PK_Start")?.Position ?? new Vector3(0, 1.5f, 0);
        _lastCheckpoint = _spawnPoint + new Vector3(0, 1.5f, 0);
        _cpTotal = CountTag("checkpoint");
        BuildHud();
        BeginRun();
    }

    int CountTag(string tag)
    {
        int n = 0;
        foreach (var e in Scene.Entities) if (e.Tag == tag) n++;
        return n;
    }

    void BuildHud()
    {
        Ui.Clear();
        var panel = Ui.Create("pk_panel", UiKind.Panel);
        panel.Anchor = new Vector2(0, 0);
        panel.Pivot = new Vector2(0, 0);
        panel.Offset = new Vector2(20, 20);
        panel.Size = new Vector2(320, 100);
        panel.Background = new Color(12, 16, 26, 170);

        var t = Ui.Create("pk_time", UiKind.Text);
        t.Anchor = new Vector2(0, 0); t.Pivot = new Vector2(0, 0);
        t.Offset = new Vector2(34, 28); t.Size = new Vector2(290, 40);
        t.Align = UiAlign.Left; t.FontSize = 30;
        t.Color = new Color(120, 230, 255, 255);
        t.Layer = 1;

        var cp = Ui.Create("pk_cp", UiKind.Text);
        cp.Anchor = new Vector2(0, 0); cp.Pivot = new Vector2(0, 0);
        cp.Offset = new Vector2(34, 74); cp.Size = new Vector2(290, 30);
        cp.Align = UiAlign.Left; cp.FontSize = 20;
        cp.Color = new Color(255, 220, 110, 255);
        cp.Layer = 1;

        var help = Ui.Create("pk_help", UiKind.Text);
        help.Anchor = new Vector2(0.5f, 1); help.Pivot = new Vector2(0.5f, 1);
        help.Offset = new Vector2(0, -18); help.Size = new Vector2(820, 36);
        help.FontSize = 18;
        help.Background = new Color(12, 16, 26, 150);
        help.Text = "Joystick mover  JUMP saltar  R reiniciar  (PC: WASD + Espacio)";

        var msg = Ui.Create("pk_msg", UiKind.Panel);
        msg.Size = new Vector2(640, 170);
        msg.FontSize = 40;
        msg.Background = new Color(12, 16, 26, 215);
        msg.Visible = false;
        msg.Layer = 5;
    }

    void ResetCheckpoints()
    {
        foreach (var e in Scene.Entities) if (e.Tag == "checkpoint") e.Active = true;
    }

    void BeginRun()
    {
        _time = 0f; _falls = 0; _checkpointIndex = 0;
        _running = true; _finished = false;
        _lastCheckpoint = _spawnPoint + new Vector3(0, 1.5f, 0);
        ResetCheckpoints();
        _pc?.RespawnAt(_lastCheckpoint);
        Ui.Require("pk_msg").Visible = false;
        RefreshHud();
    }

    void RefreshHud()
    {
        Ui.SetText("pk_time", $"{_time:0.00}s");
        Ui.SetText("pk_cp", $"Checkpoints {_checkpointIndex}/{_cpTotal}   Caidas {_falls}");
    }

    public override void Update(float dt)
    {
        if (_running && !_finished) { _time += dt; RefreshHud(); }
        if ((_finished || !_running) && Input.WasPressed("restart")) BeginRun();
    }

    public void ReachCheckpoint(Entity cp)
    {
        if (!cp.Active || _finished) return;
        cp.Active = false;
        _checkpointIndex++;
        _lastCheckpoint = cp.Position + new Vector3(0, 1.5f, 0);
        _pc?.SetCheckpoint(cp.Position);
        Particles.Burst("magic", cp.WorldPosition + Vector3.UnitY, null, 1.2f);
        Audio.Play("Audio/moneda.wav", cp.Position, 0.5f);
        RefreshHud();
    }

    public void OnFall()
    {
        if (_finished) return;
        _falls++;
        _pc?.RespawnAt(_lastCheckpoint);
        Cameras.Shake(0.35f, 0.3f);
        RefreshHud();
    }

    public void ReachGoal()
    {
        if (_finished) return;
        _finished = true; _running = false;
        var m = Ui.Require("pk_msg");
        m.Visible = true;
        m.Text = $"META! {_time:0.00}s   Caidas {_falls}   (R)";
        m.Color = new Color(140, 255, 160, 255);
        Particles.Burst("magic", Find("Player")!.WorldPosition + Vector3.UnitY, null, 3f, 120);
        Audio.Play("Audio/moneda.wav", Position, 0.7f);
    }

    public override void OnDestroy() => Ui.Clear();
}