using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using EFT;
using EFT.CameraControl;
using EFT.UI;
using SPTCompanions.Client.Net;
using UnityEngine;

namespace SPTCompanions.Client.Raid;

/// <summary>
/// Her scenes about a place, played in the raid at the spot they are about, the way Fallout does it: she comes over and
/// turns to the player, the raid stands still (<see cref="TalkPause"/>), the camera goes to her face, and her lines
/// and the replies are in a box at the bottom (<see cref="TalkBox"/>). The scene itself is the server's: everything
/// said goes into her chat as in the menus. A line that waits for another spot is held back until the two of them get
/// there; if the raid ends first, it is in her chat, and so are the replies.
/// </summary>
internal static class Talk
{
    private const string Tag = "Rhea in raid";
    private const float HerWithin = 25f;
    private const float QuietFor = 4f;
    private const float EnemyWithin = 30f;
    private const float ComingAtMost = 30f;
    private const float FaceDistance = 0.95f;
    private const float FaceFov = 45f;

    private enum State
    {
        Idle,
        Coming,
        Opening,
        Speaking,
        Sending,
    }

    /// <summary>One paragraph of hers. The first of a line may wait for a spot.</summary>
    private sealed class Page
    {
        internal string Text;
        internal SceneSpot Spot;
    }

    private static State _state = State.Idle;

    // The server's answers still to come, looked at each frame: what follows touches the game, so it runs from here
    private static readonly List<(Task Task, Action Then)> Waiting = new List<(Task, Action)>();
    private static bool _asked;
    private static bool _answered;
    private static float _askAt;
    private static float _comingSince;
    private static string _companionId;
    private static List<RaidScene> _due = new List<RaidScene>();
    private static readonly List<string> Announced = new List<string>();

    // A scene under way: what she still has to say, the replies after it, and where it goes on
    private static bool _live;
    private static readonly List<Page> Pages = new List<Page>();
    private static SceneView _replies;
    private static SceneSpot _where;
    private static RaidScene _starting;
    private static int _picked;
    private static float _inputFrom;

    // Why she can't talk where they stand, held a moment so the prompt doesn't flicker
    private static string _why;
    private static float _whyUntil;
    private static string _whyLogged;

    // The game's own HUD, and whatever other mods draw over the screen (a minimap, a radar), out of sight while they talk
    private static readonly List<KeyValuePair<CanvasGroup, float>> Hidden = new List<KeyValuePair<CanvasGroup, float>>();

    // The camera on her face
    private static bool _camera;
    private static Vector3 _eye;
    private static Quaternion _look;
    private static float _fov;
    private static Vector3 _keptPosition;
    private static Quaternion _keptRotation;
    private static bool _moved;

    // The player's own head, gear and gun. The camera is at arm's length from her, which can be inside the player's head:
    // in third person that is drawn, glasses and all. Out of the picture only while it is drawn, as the camera is moved
    private static readonly List<Renderer> You = new List<Renderer>();
    private static readonly List<Renderer> Unseen = new List<Renderer>();

    // Kept: taking a callback off again needs the very one that was put on
    private static readonly Camera.CameraCallback Before = (Action<Camera>)BeforeDrawing;
    private static readonly Camera.CameraCallback After = (Action<Camera>)AfterDrawing;

    /// <summary>The raid is paused and the box is up: the player's input is hers.</summary>
    internal static bool BlocksInput => _state == State.Speaking || _state == State.Sending;

    /// <summary>
    /// The same, and a moment longer: the click or key that ends the talk must not reach the game in the same
    /// frame (it would fire the gun, or open the menu).
    /// </summary>
    internal static bool SwallowsInput => BlocksInput || Time.unscaledTime < _swallowUntil;

    private static float _swallowUntil;

    /// <summary>She can be talked to here and now.</summary>
    internal static bool Offered { get; private set; }

    // ---------- every frame ----------

    internal static void Tick()
    {
        try
        {
            Answers();
            Run();
            MarkOnMap();
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogError($"{Tag}: the talk threw: {ex}");
            Leave("an error");
            _live = false;
            _due.Clear();
        }
    }

    private static void When<T>(Task<T> task, Action<T> then, Action<Exception> failed) =>
        Waiting.Add((task, () =>
        {
            if (task.IsFaulted || task.IsCanceled)
            {
                failed(task.Exception?.GetBaseException() ?? new OperationCanceledException());
            }
            else
            {
                then(task.Result);
            }
        }));

    private static void Answers()
    {
        for (var i = 0; i < Waiting.Count; i++)
        {
            if (Waiting[i].Task.IsCompleted)
            {
                var then = Waiting[i].Then;
                Waiting.RemoveAt(i);
                then();
                return;
            }
        }
    }

    private static void Run()
    {
        var her = Along.Bot;
        var main = Along.Main;
        var fit = her != null && main != null && !Along.IsDown && !Along.Reviving && her.GetPlayer != null
                  && her.GetPlayer.HealthController.IsAlive && main.HealthController.IsAlive;
        if (!fit)
        {
            Offered = false;
            TalkBox.HidePrompt();
            if (_state != State.Idle)
            {
                Leave("she or you can't go on");
            }

            return;
        }

        if (BlocksInput)
        {
            Frame();
            if (_state == State.Speaking)
            {
                Listen();
            }

            return;
        }

        if (_askAt < 0f)
        {
            // She has only just come in: a moment before she says where she wants to go
            _askAt = Time.time + 15f;
        }

        if (!_asked && Time.time >= _askAt)
        {
            Ask();
        }

        if (_state == State.Coming)
        {
            TalkBox.HidePrompt();
            if (Support.Current?.Kind != Support.Kind.Talk)
            {
                // Another order, or she dropped it
                _state = State.Idle;
            }
            else if (Time.time - _comingSince > ComingAtMost)
            {
                CallOff("Can't get to you here.");
            }

            return;
        }

        if (_state != State.Idle)
        {
            return;
        }

        _starting = null;
        var before = Offered;
        Offered = false;
        if (!Here(main, out var scene) || Support.BagOpen() || CommandWheel.BlocksInput)
        {
            _why = null;
            _whyLogged = null;
            TalkBox.HidePrompt();
            return;
        }

        var what = _live || scene?.Resume == true ? $"{Along.Name} has more to say" : $"{Along.Name} has something to say";
        var why = NotNow(her, main);
        if (why != null)
        {
            _why = why;
            _whyUntil = Time.time + 1f;
        }
        else if (Time.time >= _whyUntil)
        {
            _why = null;
        }

        if (_why != null)
        {
            // Said on screen: a prompt that just isn't there looks like a spot that doesn't work
            TalkBox.ShowPrompt($"{what}, {_why}", null, waiting: true);
            if (_whyLogged != _why)
            {
                _whyLogged = _why;
                CompanionsPlugin.Log.LogInfo($"{Tag}: at the spot, but she can't talk yet: {_why}.");
            }

            return;
        }

        _whyLogged = null;
        _starting = scene;
        Offered = true;
        var owner = main.GetComponent<GamePlayerOwner>();
        if (!before && owner != null && Along.IsHer(main.InteractablePlayer))
        {
            // Her menu is up already: with "Talk to Rhea" in it now
            owner.InteractionsChangedHandler();
        }

        // The key may be the game's own "interact" (F): with a menu under the crosshair it belongs to that menu
        var menu = owner != null && owner.AvailableInteractionState.Value != null;
        var key = CompanionsPlugin.RaidTalkKey.Value;
        TalkBox.ShowPrompt(what, menu || key.MainKey == KeyCode.None ? null : key.ToString());
        if (!menu && key.MainKey != KeyCode.None && (key.Modifiers.Any() ? key.IsDown() : Input.GetKeyDown(key.MainKey)))
        {
            Start();
        }
    }

    /// <summary>What she has for this raid. Asked once she is in it, and again after each scene.</summary>
    private static void Ask()
    {
        _asked = true;
        if (!TalkPause.Hooked)
        {
            _answered = true;
            return;
        }

        When(CompanionApi.RaidScenes(), answer =>
        {
            _answered = true;
            _companionId = answer.CompanionId;
            _due = answer.Scenes.Where(s => Marked(s.Spot)).ToList();
            foreach (var scene in _due.Where(s => !Announced.Contains(s.Id)))
            {
                Announced.Add(scene.Id);
                CompanionsPlugin.Log.LogInfo($"{Tag}: she has the scene {scene.Id} here, at {scene.Spot.Label} "
                                             + $"({scene.Spot.X.Value:0.0}, {scene.Spot.Y.Value:0.0}, {scene.Spot.Z.Value:0.0}){(scene.Resume ? ", left half-way" : "")}.");
                Tell($"{Along.Name} wants to stop at {scene.Spot.Label}.{HowToAsk}");
            }

            if (_due.Count == 0)
            {
                CompanionsPlugin.Log.LogInfo($"{Tag}: she has no place to talk about on this map now.");
            }
        }, ex =>
        {
            _answered = true;
            CompanionsPlugin.Log.LogWarning($"{Tag}: couldn't ask for her scenes: {ex.Message}");
        });
    }

    private static bool Marked(SceneSpot spot) => spot?.X != null && spot.Y != null && spot.Z != null;

    private static bool At(Player main, SceneSpot spot) =>
        Marked(spot) && Vector3.Distance(main.Position, new Vector3(spot.X.Value, spot.Y.Value, spot.Z.Value)) <= spot.Radius;

    // ---------- where she wants to go ----------

    private const float GoalFor = 10f;
    private static readonly List<SceneSpot> Marks = new List<SceneSpot>();
    private static float _nextMark;

    /// <summary>The spot she last told the way to, marked on screen until <see cref="GoalUntil"/>.</summary>
    internal static SceneSpot Goal { get; private set; }
    internal static float GoalUntil { get; private set; }

    /// <summary>Every spot she wants to stop at now, for a map: the one a scene goes on at, else where each could start.</summary>
    internal static IReadOnlyList<SceneSpot> OnMap => Marks;

    internal static Vector3 PlaceOf(SceneSpot spot) => new Vector3(spot.X.Value, spot.Y.Value, spot.Z.Value);

    private static string HowToAsk =>
        CompanionsPlugin.RaidWheelKey.Value.MainKey != KeyCode.None && CompanionsPlugin.RaidFollow.Value ? " Ask her the way from the order wheel." : "";

    private static SceneSpot Nearest(Player main) => _live
        ? Marked(_where) ? _where : null
        : _due.Where(s => Marked(s.Spot)).Select(s => s.Spot).OrderBy(s => (PlaceOf(s) - main.Position).sqrMagnitude).FirstOrDefault();

    /// <summary>Why she can't tell the way, greyed on the wheel; null when she can.</summary>
    internal static string WayRefusal()
    {
        var main = Along.Main;
        if (Along.IsDown)
        {
            return "she's down";
        }

        if (main == null || !_answered)
        {
            return "give her a moment";
        }

        var spot = Nearest(main);
        return spot == null ? "nowhere on this map" : At(main, spot) ? "you're there" : null;
    }

    /// <summary>"Where to?" on the wheel: her words for the nearest spot, how far and on which side, and a marker over it for a while.</summary>
    internal static void AskTheWay()
    {
        var main = Along.Main;
        var spot = main == null ? null : Nearest(main);
        if (spot == null)
        {
            return;
        }

        var place = PlaceOf(spot);
        var side = Along.Side(place, out _, out var away);
        var up = place.y - main.Position.y;

        // Only close by does a floor or a roof matter; far off it is just the lie of the land
        var height = away > 60f || Mathf.Abs(up) < 3f ? "" : up > 0f ? ", above you" : ", below you";
        var words = string.IsNullOrEmpty(spot.Way) ? char.ToUpperInvariant(spot.Label[0]) + spot.Label.Substring(1) + "." : spot.Way;
        Goal = spot;
        GoalUntil = Time.time + GoalFor;
        EFT.Communications.NotificationManager.DisplayMessageNotification($"{Along.Name}: {words} {Metres(away)} m, {side}{height}.",
            EFT.Communications.ENotificationDurationType.Long);
        CompanionsPlugin.Log.LogInfo($"{Tag}: she told you the way to {spot.Label}: {away:0} m, {side}{height}.");
    }

    internal static int Metres(float away) => away < 30f ? Mathf.RoundToInt(away) : Mathf.RoundToInt(away / 10f) * 10;

    /// <summary>Keeps Dynamic Maps' marks (when it is there) in step with where she wants to go.</summary>
    private static void MarkOnMap()
    {
        if (Time.unscaledTime < _nextMark)
        {
            return;
        }

        _nextMark = Time.unscaledTime + 0.5f;
        var now = _live ? new List<SceneSpot> { _where } : _due.Select(s => s.Spot).ToList();
        now.RemoveAll(s => !Marked(s));
        if (!now.SequenceEqual(Marks))
        {
            Marks.Clear();
            Marks.AddRange(now);
            MapMarks.Changed();
        }
    }

    private static bool Here(Player main, out RaidScene scene)
    {
        scene = null;
        if (_live)
        {
            return _where == null || At(main, _where);
        }

        scene = _due.FirstOrDefault(s => At(main, s.Spot));
        return scene != null;
    }

    /// <summary>
    /// Why they can't stop and talk now, as the end of the prompt; null when they can. The raid stands still while they
    /// talk, so it only has to be quiet enough for her to walk over.
    /// </summary>
    private static string NotNow(BotOwner her, Player main)
    {
        if (Follow.SeesEnemy(her) || Along.HitRecently(her, QuietFor) || Support.SincePlayerHurt <= QuietFor
            || (Follow.KnowsEnemy(her, QuietFor, out var place, out _) && Vector3.Distance(place, main.Position) < EnemyWithin))
        {
            return "once it's quiet";
        }

        if (Vector3.Distance(her.Position, main.Position) >= HerWithin)
        {
            return "once she's caught up";
        }

        return Support.Current != null ? "once she's done" : null;
    }

    // ---------- starting and stopping ----------

    /// <summary>The player's key, or "Talk" on her menu: she comes over.</summary>
    internal static void Start()
    {
        if (!Offered || _state != State.Idle)
        {
            return;
        }

        Offered = false;
        _state = State.Coming;
        _comingSince = Time.time;
        TalkBox.HidePrompt();
        Support.ComeAndTalk();
    }

    /// <summary>From her order: she stands in front of the player. The scene starts, or goes on.</summary>
    internal static void SheIsHere()
    {
        if (_state != State.Coming)
        {
            return;
        }

        if (_live)
        {
            Open();
            return;
        }

        var scene = _starting;
        if (scene == null)
        {
            CallOff(null);
            return;
        }

        _state = State.Opening;
        When(CompanionApi.RaidSceneBegin(scene.Id), answer =>
        {
            _due.Remove(scene);
            _live = true;
            _where = scene.Spot;
            CompanionsPlugin.Log.LogInfo($"{Tag}: the scene {scene.Id} {(scene.Resume ? "goes on" : "starts")}.");
            Take(answer, first: true);
            if (_state == State.Opening)
            {
                Open();
            }
        }, ex =>
        {
            CompanionsPlugin.Log.LogWarning($"{Tag}: the scene couldn't start: {ex.Message}");
            _due.Remove(scene);
            CallOff(null);
        });
    }

    /// <summary>Before it began: she drops it and goes back to what she was doing.</summary>
    internal static void CallOff(string why)
    {
        if (why != null)
        {
            Tell($"{Along.Name}: {why}");
        }

        _state = State.Idle;
        if (Support.Current?.Kind == Support.Kind.Talk)
        {
            Support.Done("the talk is off");
        }
    }

    private static void Open()
    {
        var her = Along.Bot;
        var main = Along.Main;
        if (her == null || main == null || (Pages.Count == 0 && _replies == null))
        {
            Finish();
            return;
        }

        _state = State.Speaking;
        _picked = 0;
        TalkPause.On();
        LookAtHer(her, main);
        HideHud();
        Draw();
    }

    /// <summary>The box closes and the raid goes on; what is left of the scene stays for later.</summary>
    private static void Leave(string why)
    {
        var was = _state;
        if (BlocksInput)
        {
            _swallowUntil = Time.unscaledTime + 0.3f;
        }

        _state = State.Idle;
        LookAway();
        ShowHud();
        TalkBox.Hide();
        TalkPause.Off();
        if (was != State.Idle)
        {
            CompanionsPlugin.Log.LogInfo($"{Tag}: the talk stops: {why}.");
        }

        if (Support.Current?.Kind == Support.Kind.Talk)
        {
            Support.Done("talked");
        }
    }

    private static void Finish()
    {
        Leave("it is over");
        _live = false;
        _where = null;
        Goal = null;
        Pages.Clear();
        _replies = null;

        // Another scene may have opened behind this one
        _asked = false;
        _askAt = Time.time + 5f;
    }

    internal static void Reset()
    {
        Leave("the raid is over");
        Waiting.Clear();
        _asked = false;
        _answered = false;
        _askAt = -1f;
        Goal = null;
        GoalUntil = 0f;
        Marks.Clear();
        _live = false;
        _where = null;
        _starting = null;
        _replies = null;
        Pages.Clear();
        _due.Clear();
        Announced.Clear();
        Offered = false;
        _why = null;
        _whyLogged = null;
        TalkBox.HidePrompt();
    }

    private static void Tell(string text) => EFT.Communications.NotificationManager.DisplayMessageNotification(text);

    // ---------- the conversation ----------

    /// <summary>What the server said next: her lines as pages of a paragraph each, and the replies after them.</summary>
    private static void Take(SceneChooseResponse answer, bool first)
    {
        for (var i = 0; i < answer.Messages.Count; i++)
        {
            var message = answer.Messages[i];
            if (message.Role != Roles.Companion)
            {
                continue;
            }

            // The opening is where they already stand
            var spot = first ? null : i < answer.Spots.Count ? answer.Spots[i] : null;
            first = false;
            foreach (var paragraph in message.Text.Split(new[] { "\n\n" }, StringSplitOptions.RemoveEmptyEntries))
            {
                Pages.Add(new Page { Text = paragraph.Trim(), Spot = spot });
                spot = null;
            }
        }

        _replies = answer.Scene;
    }

    private static bool Choosing => Pages.Count <= 1 && _replies != null && _replies.Choices.Count > 0;

    private static void Draw()
    {
        _inputFrom = Time.unscaledTime + 0.2f;
        TalkBox.Show(Along.Name, Pages.Count > 0 ? Pages[0].Text : null, Choosing ? _replies.Choices.Select(c => c.Text).ToList() : null, _picked);
    }

    private static void Listen()
    {
        if (Time.unscaledTime < _inputFrom)
        {
            return;
        }

        if (Input.GetKeyDown(KeyCode.Escape))
        {
            // What is on screen is what she says again when you come back to it
            Leave("you stepped away");
            return;
        }

        // Only these two go on: a click or an F too many shouldn't skip a line of hers
        var go = Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter);
        if (!Choosing)
        {
            if (go)
            {
                Next();
            }

            return;
        }

        var count = _replies.Choices.Count;
        for (var i = 0; i < count && i < 9; i++)
        {
            if (Input.GetKeyDown(KeyCode.Alpha1 + i) || Input.GetKeyDown(KeyCode.Keypad1 + i))
            {
                _picked = i;
                TalkBox.Pick(_picked);
                return;
            }
        }

        var wheel = Input.mouseScrollDelta.y;
        var move = Input.GetKeyDown(KeyCode.DownArrow) || Input.GetKeyDown(KeyCode.RightArrow) || Input.GetKeyDown(KeyCode.S)
                   || Input.GetKeyDown(KeyCode.D) || wheel < -0.01f ? 1
            : Input.GetKeyDown(KeyCode.UpArrow) || Input.GetKeyDown(KeyCode.LeftArrow) || Input.GetKeyDown(KeyCode.W)
              || Input.GetKeyDown(KeyCode.A) || wheel > 0.01f ? -1 : 0;
        if (move != 0)
        {
            _picked = (_picked + move + count) % count;
            TalkBox.Pick(_picked);
        }
        else if (go)
        {
            Choose(_picked);
        }
    }

    /// <summary>On to her next paragraph; one that belongs to another spot waits until they get there.</summary>
    private static void Next()
    {
        if (Pages.Count > 0)
        {
            Pages.RemoveAt(0);
        }

        if (Pages.Count == 0 && _replies == null)
        {
            Finish();
            return;
        }

        if (Pages.Count > 0 && Marked(Pages[0].Spot))
        {
            _where = Pages[0].Spot;
            Pages[0].Spot = null;
            if (Along.Main != null && !At(Along.Main, _where))
            {
                Leave($"it goes on at {_where.Label}");
                Tell($"{Along.Name} wants to go on to {_where.Label}.{HowToAsk}");
                return;
            }
        }

        Draw();
    }

    private static void Choose(int index)
    {
        _state = State.Sending;
        TalkBox.Pick(index);
        When(CompanionApi.ChooseReply(_companionId, _replies, _replies.Choices[index].Id), answer =>
        {
            _picked = 0;
            Pages.Clear();
            // A page of nothing in front, so moving on checks where her next line belongs
            Pages.Add(new Page());
            Take(answer, first: false);
            if (_state == State.Sending)
            {
                _state = State.Speaking;
                Next();
            }
        }, ex =>
        {
            CompanionsPlugin.Log.LogWarning($"{Tag}: your reply didn't go through: {ex.Message}");
            Leave("the reply didn't go through");
            Tell("Your reply didn't go through. The rest is in her chat.");
            _live = false;
            Pages.Clear();
            _replies = null;
        });
    }

    // ---------- the camera ----------

    /// <summary>The camera at arm's length from her face, on the player's side of her.</summary>
    private static void LookAtHer(BotOwner her, Player main)
    {
        var camera = CameraManager.Instance?.Camera;
        if (camera == null)
        {
            return;
        }

        var head = her.GetPlayer.PlayerBones.Head.position;
        var toPlayer = main.PlayerBones.Head.position - head;
        toPlayer.y = 0f;
        toPlayer = toPlayer.sqrMagnitude < 0.01f ? her.LookDirection : toPlayer.normalized;
        var distance = FaceDistance;
        if (Physics.SphereCast(head, 0.1f, toPlayer, out var wall, FaceDistance, LayersMaskController.HighPolyWithTerrainMask))
        {
            distance = Mathf.Max(0.45f, wall.distance);
        }

        // Aimed under her chin, so her face is above the box
        var aim = head + Vector3.down * 0.1f;
        _eye = head + toPlayer * distance;
        _look = Quaternion.LookRotation(aim - _eye, Vector3.up);
        if (!_camera)
        {
            _fov = camera.fieldOfView;
            _camera = true;
            _moved = false;
            You.Clear();
            Unseen.Clear();
            foreach (var part in main.gameObject.GetComponentsInChildren<Renderer>())
            {
                You.Add(part);
            }

            var apart = main.PlayerBones.Head.position - head;
            apart.y = 0f;
            CompanionsPlugin.Log.LogInfo($"{Tag}: the camera is {distance:0.00} m from her face, your head {apart.magnitude:0.00} m; {You.Count} part(s) of you left out of the picture.");
            Camera.onPreCull += Before;
            Camera.onPostRender += After;
        }
    }

    private static void Frame()
    {
        var camera = CameraManager.Instance?.Camera;
        if (_camera && camera != null)
        {
            camera.fieldOfView = FaceFov;
        }

        foreach (var hidden in Hidden)
        {
            if (hidden.Key != null)
            {
                hidden.Key.alpha = 0f;
            }
        }
    }

    /// <summary>The game's HUD (her menu, the health panel) and a minimap would lie over the picture.</summary>
    private static void HideHud()
    {
        if (Hidden.Count > 0)
        {
            return;
        }

        try
        {
            var screen = CommonUI.Instance?.EftBattleUIScreen;
            HideUi(screen != null ? screen.gameObject : null);
            foreach (var canvas in UnityEngine.Object.FindObjectsOfType<Canvas>())
            {
                // Ours are all under something called Companions...
                if (canvas.isRootCanvas && canvas.renderMode != RenderMode.WorldSpace && !canvas.transform.root.name.StartsWith("Companions"))
                {
                    HideUi(canvas.gameObject);
                }
            }
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogInfo($"{Tag}: the HUD stays up while you talk: {ex.Message}");
        }
    }

    private static void HideUi(GameObject ui)
    {
        if (ui == null)
        {
            return;
        }

        var group = ui.GetComponent<CanvasGroup>();
        if (group == null)
        {
            group = ui.AddComponent<CanvasGroup>();
        }

        Hidden.Add(new KeyValuePair<CanvasGroup, float>(group, group.alpha));
        group.alpha = 0f;
    }

    private static void ShowHud()
    {
        foreach (var hidden in Hidden)
        {
            if (hidden.Key != null)
            {
                hidden.Key.alpha = hidden.Value;
            }
        }

        Hidden.Clear();
    }

    private static void LookAway()
    {
        if (!_camera)
        {
            return;
        }

        _camera = false;
        Camera.onPreCull -= Before;
        Camera.onPostRender -= After;
        var camera = CameraManager.Instance?.Camera;
        if (camera != null)
        {
            Restore(camera);
            camera.fieldOfView = _fov;
        }

        // Also with the camera gone
        ShowYou();
        You.Clear();
    }

    // Only while it is drawn: the game's own code finds the camera where it left it
    private static void BeforeDrawing(Camera camera)
    {
        if (_camera && camera == CameraManager.Instance?.Camera)
        {
            if (!_moved)
            {
                _keptPosition = camera.transform.position;
                _keptRotation = camera.transform.rotation;
            }

            // Last of all before it is drawn: a mod with a camera of its own (Third Person Overhaul) has placed it by now
            camera.transform.SetPositionAndRotation(_eye, _look);
            camera.fieldOfView = FaceFov;
            _moved = true;
            HideYou();
        }
    }

    private static void AfterDrawing(Camera camera)
    {
        if (_moved && camera == CameraManager.Instance?.Camera)
        {
            Restore(camera);
        }
    }

    private static void Restore(Camera camera)
    {
        if (_moved)
        {
            camera.transform.SetPositionAndRotation(_keptPosition, _keptRotation);
            _moved = false;
            ShowYou();
        }
    }

    private static void HideYou()
    {
        if (Unseen.Count > 0)
        {
            return;
        }

        foreach (var part in You)
        {
            // Left alone when something else has hidden it already
            if (part != null && !part.forceRenderingOff)
            {
                part.forceRenderingOff = true;
                Unseen.Add(part);
            }
        }
    }

    private static void ShowYou()
    {
        foreach (var part in Unseen)
        {
            if (part != null)
            {
                part.forceRenderingOff = false;
            }
        }

        Unseen.Clear();
    }
}
