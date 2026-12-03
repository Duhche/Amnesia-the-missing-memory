using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

// fades to black, loads the next scene, then fades back in.
// just call SceneFader.GoTo("Level1(day)") from any script.
// the scene has to be in the Build Profiles scene list.
public class SceneFader : MonoBehaviour
{
    const float FadeSeconds = 1f;
    const string MenuScene = "MainMenu";

    // text shown on the black screen before these scenes (not when you load them from the menu)
    static readonly Dictionary<string, string> BlackScreenText = new Dictionary<string, string>
    {
        { "Level2(night)", "One week later..." },
    };
    const float TextFadeSeconds = 0.8f;
    const float TextHoldSeconds = 2.2f;

    static SceneFader instance;
    float alpha;
    bool busy;
    string text;      // what's on the black screen right now
    float textAlpha;

    // true while it's fading or loading (the pause menu won't open then)
    public static bool IsBusy => instance != null && instance.busy;

    public static void GoTo(string sceneName, bool waitForAchievements = true)
    {
        if (!Application.CanStreamedLevelBeLoaded(sceneName))
        {
            Debug.LogError($"[SceneFader] Scene '{sceneName}' isn't in File > Build Profiles > Scene List (or is misspelled).");
            return;
        }

        // makes itself the first time it's needed
        if (instance == null)
        {
            instance = new GameObject("SceneFader").AddComponent<SceneFader>();
            DontDestroyOnLoad(instance.gameObject); // stays alive in the next scene so it can fade back in
        }
        if (!instance.busy) instance.StartCoroutine(instance.Run(sceneName, waitForAchievements));
    }

    IEnumerator Run(string sceneName, bool waitForAchievements)
    {
        busy = true;
        bool fromMenu = SceneManager.GetActiveScene().name == MenuScene;

        // wait for the achievement pop-ups to finish first
        while (waitForAchievements && AchievementManager.Instance != null && AchievementManager.Instance.IsBusy)
            yield return null;

        // fade out
        AudioManager.Play(AudioManager.Sfx.SceneChange);
        GameState.InputLocked = true;
        for (alpha = 0; alpha < 1; alpha += Time.unscaledDeltaTime / FadeSeconds) yield return null;
        alpha = 1;

        // "One week later..." on the black screen
        if (!fromMenu && BlackScreenText.TryGetValue(sceneName, out text))
        {
            for (textAlpha = 0; textAlpha < 1; textAlpha += Time.unscaledDeltaTime / TextFadeSeconds) yield return null;
            textAlpha = 1;
            yield return new WaitForSecondsRealtime(TextHoldSeconds);
            for (; textAlpha > 0; textAlpha -= Time.unscaledDeltaTime / TextFadeSeconds) yield return null;
            textAlpha = 0;
            text = null;
        }

        yield return SceneManager.LoadSceneAsync(sceneName);
        GameState.InputLocked = false;

        // fade in
        for (; alpha > 0; alpha -= Time.unscaledDeltaTime / FadeSeconds) yield return null;
        alpha = 0;
        busy = false;
    }

    void OnGUI()
    {
        if (alpha <= 0) return;
        GUI.depth = -1000; // draw over everything else
        GameUI.Fill(new Rect(0, 0, Screen.width, Screen.height), new Color(0, 0, 0, alpha));

        if (text != null)
        {
            GUIStyle style = GameUI.Text(44, TextAnchor.MiddleCenter, FontStyle.Italic);
            style.normal.textColor = new Color(0.85f, 0.85f, 0.85f, textAlpha);
            GUI.Label(new Rect(0, 0, Screen.width, Screen.height), text, style);
        }
    }
}
