using UnityEngine;
using DigitalRuby.WeatherMaker;
using System.Collections;
using Unity.VisualScripting;

public class WeatherMakerTimeController : MonoBehaviour
{
    public static WeatherMakerTimeController instance;

    void Awake()
    {
        if (instance == null) instance = this;
        else Destroy(gameObject);
    }

    public int GetCurHTime()
    {
        WeatherMakerDayNightCycleManagerScript cycle =
           WeatherMakerDayNightCycleManagerScript.Instance;

        if (cycle == null)
        {
            Debug.LogError("DayNightCycleManager을 찾을 수 없습니다.");
            return 0;
        }

        float timeOfDay = cycle.TimeOfDay;

        int hour = Mathf.FloorToInt(timeOfDay / 3600f);
        return hour;
    }

    public void SetTime(int hour, int minute = 0)
    {
        WeatherMakerDayNightCycleManagerScript cycle =
            WeatherMakerDayNightCycleManagerScript.Instance;

        if (cycle == null)
        {
            Debug.LogError("DayNightCycleManager을 찾을 수 없습니다.");
            return;
        }

        hour = Mathf.Clamp(hour, 0, 23);
        minute = Mathf.Clamp(minute, 0, 59);

        cycle.TimeOfDay = (hour * 3600f) + (minute * 60f);
    }

    public void SetTimeSpeed(float speed)
    {
        WeatherMakerDayNightCycleManagerScript cycle =
            WeatherMakerDayNightCycleManagerScript.Instance;

        if (cycle == null)
        {
            Debug.LogError("DayNightCycleManager을 찾을 수 없습니다.");
            return;
        }

        cycle.Speed = speed;
    }

    public void PlayTimeTransition(int eHour, float duration)
    {
        StartCoroutine(IPlayTimeTransition(eHour, duration));
    }

    private IEnumerator IPlayTimeTransition(int eHour, float duration)
    {
        WeatherMakerDayNightCycleManagerScript cycle =
            WeatherMakerDayNightCycleManagerScript.Instance;
        if (cycle == null) yield break;

        // Keep the exact displayed time, including minutes and seconds, as the starting point.
        float startTime = cycle.TimeOfDay;
        float endTime = Mathf.Clamp(eHour, 0, 23) * 3600f;
        float elapsed = 0f;

        while (elapsed < duration)
        {
            elapsed += Time.unscaledDeltaTime;

            float ratio = Mathf.Clamp01(elapsed / duration);
            ratio = Mathf.SmoothStep(0f, 1f, ratio);

            cycle.TimeOfDay = Mathf.Lerp(startTime, endTime, ratio);

            yield return null;
        }

        cycle.TimeOfDay = endTime;
    }

    public void SetMorning()
    {
        SetTime(6, 0);
    }

    public void SetNoon()
    {
        SetTime(12, 0);
    }

    public void SetEvening()
    {
        SetTime(18, 0);
    }

    public void SetNight()
    {
        SetTime(22, 0);
    }
}
