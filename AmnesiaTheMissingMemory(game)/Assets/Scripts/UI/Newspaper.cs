using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

// the newspaper you see when you start a new game, before the first night.
// press space to put it down. the controls window shows after it.
// it makes itself when the game starts, the main menu just sets Pending = true.
public class Newspaper : MonoBehaviour
{
    const string ShowInScene = "Level1(night)";
    const float FadeSeconds = 0.6f;

    // the main menu turns this on for a new game, so continuing a save doesn't show it again
    public static bool Pending;
    public static bool IsShowing { get; private set; }

    float shownFor;
    bool unlockNextFrame;

    // runs once when you hit Play, the object then stays alive through every scene
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Create()
    {
        Pending = false;
        IsShowing = false;
        GameObject go = new GameObject("Newspaper");
        go.AddComponent<Newspaper>();
        DontDestroyOnLoad(go);
    }

    void OnEnable() => SceneManager.sceneLoaded += OnSceneLoaded;
    void OnDisable() => SceneManager.sceneLoaded -= OnSceneLoaded;

    void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        IsShowing = Pending && scene.name == ShowInScene;
        Pending = false;
        shownFor = 0;
    }

    void Update()
    {
        if (unlockNextFrame) { unlockNextFrame = false; GameState.InputLocked = false; }
        if (!IsShowing || PauseMenu.IsPaused || SceneFader.IsBusy) return;

        GameState.InputLocked = true; // can't walk around while reading
        shownFor += Time.unscaledDeltaTime;

        Keyboard kb = Keyboard.current;
        if (shownFor > 1f && kb != null && kb.spaceKey.wasPressedThisFrame) // wait a sec so it isn't skipped by accident
        {
            IsShowing = false;
            unlockNextFrame = true;
        }
    }

    void OnGUI()
    {
        if (!IsShowing) return;
        GUI.depth = -150; // over the game and the controls window, under the pause menu and the fade
        float s = GameUI.Scale;
        float fade = Mathf.Clamp01(shownFor / FadeSeconds);

        GameUI.Fill(new Rect(0, 0, Screen.width, Screen.height), new Color(0, 0, 0, 0.9f * fade));

        Color oldColor = GUI.color;
        Matrix4x4 oldMatrix = GUI.matrix;
        GUI.color = new Color(1, 1, 1, fade);

        float w = 700 * s, h = 620 * s;
        Rect paper = new Rect((Screen.width - w) / 2, (Screen.height - h) / 2, w, h);
        GUIUtility.RotateAroundPivot(-2f, paper.center); // a little crooked, like it was dropped on a table

        Color ink = new Color(0.1f, 0.09f, 0.08f, fade);
        GameUI.Fill(paper, new Color(0.92f, 0.89f, 0.8f, fade));

        float x = paper.x + 40 * s, y = paper.y + 30 * s, inner = w - 80 * s;

        // masthead
        GUI.Label(new Rect(x, y, inner, 70 * s), "THE PINE HOLLOW HERALD", Ink(46, TextAnchor.MiddleCenter, FontStyle.Bold, ink));
        y += 72 * s;
        GameUI.Fill(new Rect(x, y, inner, 3 * s), ink);
        Rect dateLine = new Rect(x, y + 4 * s, inner, 26 * s);
        GUI.Label(dateLine, "Vol. XII  ·  No. 47", Ink(14, TextAnchor.MiddleLeft, FontStyle.Normal, ink));
        GUI.Label(dateLine, "SUNDAY EDITION", Ink(14, TextAnchor.MiddleCenter, FontStyle.Bold, ink));
        GUI.Label(dateLine, "Price 50¢", Ink(14, TextAnchor.MiddleRight, FontStyle.Normal, ink));
        y += 32 * s;
        GameUI.Fill(new Rect(x, y, inner, 1.5f * s), ink);
        y += 20 * s;

        // headline
        GUI.Label(new Rect(x, y, inner, 120 * s), "DEPUTY'S WIFE MURDERED", Ink(56, TextAnchor.MiddleCenter, FontStyle.Bold, ink));
        y += 120 * s;
        GUI.Label(new Rect(x, y, inner, 40 * s), "Suspect still not found", Ink(26, TextAnchor.MiddleCenter, FontStyle.Italic, ink));
        y += 55 * s;
        GameUI.Fill(new Rect(x + inner * 0.3f, y, inner * 0.4f, 1.5f * s), ink);
        y += 25 * s;

        // the story, one column
        GUI.Label(new Rect(x, y, inner, 220 * s),
            "The wife of a local deputy was found murdered in the woods outside Pine Hollow.\n\n" +
            "Police have no suspect yet. Whoever did this has not been found.\n\n" +
            "Residents are asked to stay out of the forest after dark.",
            Ink(21, TextAnchor.UpperCenter, FontStyle.Normal, ink));

        GUI.matrix = oldMatrix;
        GUI.color = oldColor;

        // hint under the paper (not crooked)
        GUIStyle hint = GameUI.Text(22, TextAnchor.MiddleCenter, FontStyle.Italic);
        hint.normal.textColor = new Color(0.75f, 0.75f, 0.75f, fade);
        GUI.Label(new Rect(0, paper.yMax + 15 * s, Screen.width, 40 * s), "Press [SPACE] to continue", hint);
    }

    // dark "ink" text style
    static GUIStyle Ink(int size, TextAnchor anchor, FontStyle style, Color color)
    {
        GUIStyle s = GameUI.Text(size, anchor, style);
        s.normal.textColor = color;
        return s;
    }
}
