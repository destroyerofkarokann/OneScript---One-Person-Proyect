public class Juego : ScriptBehaviour
{
    public int Gems;
    public int Total;
    public int Score;
    public bool Over;
    float _clock;
    int _shownSeconds = -1;
    readonly List<Entity> _gems = new();
    readonly List<(Entity Entity, Vector3 Spawn)> _enemies = new();

    public override void Start()
    {
        BindInput();
        _gems.Clear();
        _enemies.Clear();
        foreach (var e in Scene.Entities)
        {
            if (e.Tag == "gem") _gems.Add(e);
            else if (e.Tag == "enemy") _enemies.Add((e, e.Position));
        }
        Total = _gems.Count;
        Gems = 0;
        Score = 0;
        Over = false;
        _clock = 0;
        Nav.Build(Vector3.Zero, new Vector2(90, 90), 0.6f);
        BuildHud();
        Refresh();
    }

    void BindInput()
    {
        Input.Bind("left", "key:A");
        Input.Bind("left", "key:Left");
        Input.Bind("right", "key:D");
        Input.Bind("right", "key:Right");
        Input.Bind("fwd", "key:W");
        Input.Bind("fwd", "key:Up");
        Input.Bind("back", "key:S");
        Input.Bind("back", "key:Down");
        Input.DefineAxis("move_x", "left", "right", "padaxis:LeftX+");
        Input.DefineAxis("move_y", "back", "fwd", "padaxis:LeftY-");
        Input.Bind("jump", "key:Space");
        Input.Bind("jump", "pad:RightFaceDown");
        Input.Bind("attack", "key:J");
        Input.Bind("attack", "pad:RightFaceLeft");
        Input.Bind("restart", "key:R");
    }

    void BuildHud()
    {
        Ui.Clear();

        var panel = Ui.Create("panel", UiKind.Panel);
        panel.Anchor = new Vector2(0, 0);
        panel.Pivot = new Vector2(0, 0);
        panel.Offset = new Vector2(20, 20);
        panel.Size = new Vector2(340, 112);
        panel.Background = new Color(12, 16, 26, 170);

        var gems = Ui.Create("gemas", UiKind.Text);
        gems.Anchor = new Vector2(0, 0);
        gems.Pivot = new Vector2(0, 0);
        gems.Offset = new Vector2(34, 30);
        gems.Size = new Vector2(310, 38);
        gems.Align = UiAlign.Left;
        gems.FontSize = 28;
        gems.Color = new Color(120, 230, 255, 255);
        gems.Layer = 1;

        var vida = Ui.Create("vida", UiKind.Bar);
        vida.Anchor = new Vector2(0, 0);
        vida.Pivot = new Vector2(0, 0);
        vida.Offset = new Vector2(38, 82);
        vida.Size = new Vector2(300, 28);
        vida.Fill = new Color(230, 70, 80, 255);
        vida.FontSize = 18;
        vida.Layer = 1;

        var puntos = Ui.Create("puntos", UiKind.Text);
        puntos.Anchor = new Vector2(1, 0);
        puntos.Pivot = new Vector2(1, 0);
        puntos.Offset = new Vector2(-24, 24);
        puntos.Size = new Vector2(300, 44);
        puntos.Align = UiAlign.Right;
        puntos.FontSize = 32;
        puntos.Color = new Color(255, 220, 110, 255);

        var tiempo = Ui.Create("tiempo", UiKind.Text);
        tiempo.Anchor = new Vector2(0.5f, 0);
        tiempo.Pivot = new Vector2(0.5f, 0);
        tiempo.Offset = new Vector2(0, 22);
        tiempo.Size = new Vector2(180, 46);
        tiempo.FontSize = 34;
        tiempo.Background = new Color(12, 16, 26, 150);

        var ayuda = Ui.Create("ayuda", UiKind.Text);
        ayuda.Anchor = new Vector2(0.5f, 1);
        ayuda.Pivot = new Vector2(0.5f, 1);
        ayuda.Offset = new Vector2(0, -18);
        ayuda.Size = new Vector2(760, 38);
        ayuda.FontSize = 20;
        ayuda.Background = new Color(12, 16, 26, 150);
        ayuda.Text = "WASD mover   Espacio saltar   J atacar   R reiniciar";

        var mensaje = Ui.Create("mensaje", UiKind.Panel);
        mensaje.Size = new Vector2(640, 170);
        mensaje.FontSize = 40;
        mensaje.Background = new Color(12, 16, 26, 215);
        mensaje.Visible = false;
        mensaje.Layer = 5;
    }

    public void Refresh()
    {
        var player = Find("Jugador")?.GetComponent<Jugador>();
        Ui.SetText("gemas", $"Gemas {Gems}/{Total}");
        if (player != null)
        {
            Ui.SetValue("vida", player.Lives / (float)player.MaxLives);
            Ui.SetText("vida", $"Vida {player.Lives}/{player.MaxLives}");
        }
        Ui.SetText("puntos", $"{Score} pts");
    }

    public override void Update(float dt)
    {
        if (Over)
        {
            if (Input.WasPressed("restart")) Restart();
            return;
        }
        _clock += dt;
        int s = (int)_clock;
        if (s != _shownSeconds)
        {
            _shownSeconds = s;
            Ui.SetText("tiempo", $"{s / 60:00}:{s % 60:00}");
        }
    }

    public void CollectGem(Entity gem)
    {
        if (Over || !gem.Active) return;
        gem.Active = false;
        Gems++;
        Score += 100;
        Refresh();
        if (Gems >= Total) End(true);
    }

    public void EnemyDefeated(Entity enemy)
    {
        if (!enemy.Active) return;
        enemy.Active = false;
        Score += 250;
        Refresh();
        After(6f, () =>
        {
            if (Over) return;
            foreach (var (e, spawn) in _enemies)
            {
                if (e != enemy) continue;
                e.Position = spawn;
                e.Active = true;
                Particles.Burst("smoke", spawn + Vector3.UnitY, null, 1.2f);
            }
        });
    }

    public void PlayerHurt(int lives)
    {
        Refresh();
        if (lives <= 0) End(false);
    }

    void End(bool won)
    {
        Over = true;
        var m = Ui.Require("mensaje");
        m.Visible = true;
        m.Text = won ? $"Ganaste! {Score} pts en {_shownSeconds}s  (R)" : "Te atraparon  -  R para reintentar";
        m.Color = won ? new Color(140, 255, 160, 255) : new Color(255, 120, 120, 255);
        foreach (var (e, _) in _enemies)
        {
            if (e.GetComponent<NavAgent>() is { } agent)
            {
                agent.Target = "";
                agent.Stop();
            }
        }
        if (won) Particles.Burst("magic", Find("Jugador")!.WorldPosition + Vector3.UnitY, null, 3f, 120);
    }

    void Restart()
    {
        Over = false;
        Gems = 0;
        Score = 0;
        _clock = 0;
        _shownSeconds = -1;
        foreach (var g in _gems) g.Active = true;
        foreach (var (e, spawn) in _enemies)
        {
            e.Position = spawn;
            e.Active = true;
            if (e.GetComponent<NavAgent>() is { } agent) agent.Target = "Jugador";
        }
        Find("Jugador")?.GetComponent<Jugador>()?.ResetPlayer();
        Ui.Require("mensaje").Visible = false;
        Refresh();
    }

    public override void OnDestroy() => Ui.Clear();
}
