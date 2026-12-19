using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using Potan.CoreUtils;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.Serialization;

public class AudioManager : MonoSingleton<AudioManager>
{
    [Header("Audio Sources")]
    [SerializeField] private AudioSource sfx2DSource;
    [SerializeField] private AudioSource bgmSource;
    [SerializeField] private AudioSource sfx3DSourcePrefab;
    [SerializeField] private AudioSource ambient3DSourcePrefab;

    [Header("Audio Clips - Preload (Game Start)")]
    [FormerlySerializedAs("audioDataSO")]
    [SerializeField] private AudioDataSO preloadAudioDataSO;

    [Header("Audio Clips - Addressables")]
    [SerializeField] private string audioDataLabel = "AudioData";

    private readonly Dictionary<string, AudioData> _audioRegistry = new();
    private AsyncOperationHandle<IList<AudioDataSO>> _addressableHandle;

    public bool IsAddressablesLoaded { get; private set; }
    public event Action OnAudioDataLoaded;

    private struct BgmPlaybackState
    {
        public string id;
        public AudioClip clip;
        public float volume;
        public float pitch;
        public int timeSamples;
        public bool loop;
    }

    private readonly Stack<BgmPlaybackState> _bgmHistory = new();
    public string PreviousBgmId
    {
        get
        {
            if (_bgmHistory.Count == 0) return null;
            return _bgmHistory.Peek().id;
        }
    }
    private CancellationTokenSource _bgmTransitionCancellationTokenSource;

    private string _currentBgmId;
    public string CurrentBgmId => _currentBgmId;
    public string RequestedBgmId { get; private set; }
    public bool IsBgmPlaying(string id) => bgmSource != null && bgmSource.isPlaying
        && string.Equals(_currentBgmId, id, StringComparison.Ordinal)
        && string.Equals(RequestedBgmId, id, StringComparison.Ordinal);
    private float _currentBgmBaseVolume = 1f;

    private readonly List<AudioSource> _audioSourcesPool = new();
    private readonly List<AudioSource> _ambient3DSourcesPool = new();
    private readonly HashSet<AudioSource> _activeAmbient3DSources = new();
    private bool _isAmbient3DPaused;

    private CancellationTokenSource _bgmFadeCancellationTokenSource;

    protected override void OnAwake()
    {
        _audioRegistry.Clear();

        // 1. 게임 시작 즉시 재생되어야 하는 Preload SO 동기 로드
        if (preloadAudioDataSO != null)
        {
            RegisterAudioDataSO(preloadAudioDataSO);
        }
        else
        {
            Debug.LogWarning("[AudioManager] Preload AudioDataSO가 할당되지 않았습니다.", this);
        }

        if (bgmSource != null)
            bgmSource.spatialBlend = 0f;

        // 2. 동일한 라벨을 가진 모든 AudioDataSO 비동기 로드
        LoadAddressableAudioDataAsync().Forget();
    }

    public AudioData GetData(string id)
    {
        return TryGetData(id, out var data) ? data : default;
    }

    public void PlaySfx2D(string id)
    {
        if (!TryGetData(id, out var data))
            return;

        sfx2DSource.spatialBlend = 0f;
        sfx2DSource.pitch = data.pitch;
        sfx2DSource.PlayOneShot(data.clip, data.volume);
    }

    public void PlaySfx3D(string id, Vector3 position, float? minDistance = null, float? maxDistance = null,
        AudioRolloffMode? rolloffMode = null, float startSeconds = 0f, float volumeScale = 1f)
    {
        if (!TryGetData(id, out var data))
            return;

        AudioSource source = GetAudioSource(position);

        source.Stop();
        source.clip = data.clip;
        source.volume = data.volume * volumeScale;
        if (source.clip && startSeconds > 0 && startSeconds < source.clip.length)
            source.timeSamples = Mathf.RoundToInt(startSeconds * source.clip.frequency);
        source.pitch = data.pitch;
        source.spatialBlend = 1f;
        source.loop = false;
        source.playOnAwake = false;

        source.minDistance = Mathf.Max(0.01f, minDistance ?? sfx3DSourcePrefab.minDistance);
        source.maxDistance = Mathf.Max(source.minDistance + 0.01f, maxDistance ?? sfx3DSourcePrefab.maxDistance);
        source.rolloffMode = rolloffMode ?? sfx3DSourcePrefab.rolloffMode;
        source.dopplerLevel = sfx3DSourcePrefab.dopplerLevel;
        source.Play();

        ReturnWhenFinishedAsync(
            source,
            destroyCancellationToken
        ).Forget();
    }

    public void PlayBgm(string id)
    {
        if (!TryGetData(id, out var data))
            return;

        _bgmHistory.Clear();

        StartBgmTransition(id, data.clip, data.volume, data.pitch, 0, true, 0f, 0f);
    }

    public void PlayBgm(
        AudioClip clip,
        float volume = 1f,
        float pitch = 1f)
    {
        if (clip == null)
            return;

        _bgmHistory.Clear();

        CancelBgmFade();

        StartBgmTransition(null, clip, volume, pitch, 0, true, 0f, 0f);
    }

    public void PlayBgmFadeIn(string id, float fadeDuration = 1f)
    {
        if (!TryGetData(id, out AudioData data)) return;

        _bgmHistory.Clear();

        StartBgmTransition(id, data.clip, data.volume, data.pitch, 0, true, 0f, fadeDuration);
    }

    public bool PlayTemporaryBgm(string id, float fadeOutDuration = 0.5f, float fadeInDuration = 0.5f, bool resumePreviousPosition = true)
    {
        if (!TryGetData(id, out AudioData data)) return false;
        if (data.clip == null || bgmSource == null) return false;

        if (string.Equals(_currentBgmId, id, StringComparison.Ordinal)) return false;

        if (bgmSource.clip != null)
        {
            BgmPlaybackState currentState = CaptureCurrentBgmState(resumePreviousPosition);
            _bgmHistory.Push(currentState);
        }

        StartBgmTransition(id, data.clip, data.volume, data.pitch, 0, true, fadeOutDuration, fadeInDuration);
        return _bgmHistory.Count > 0;
    }

    public void ChangeBgm(string id, float fadeOutDuration = 0.5f, float fadeInDuration = 0.5f)
    {
        if (!TryGetData(id, out AudioData data)) return;

        if (string.Equals(_currentBgmId, id, StringComparison.Ordinal)) return;

        _bgmHistory.Clear();

        StartBgmTransition(id, data.clip, data.volume, data.pitch, 0, true, fadeOutDuration, fadeInDuration);
    }

    public void RestorePreviousBgm(float fadeOutDuration = 0.5f, float fadeInDuration = 0.5f)
    {
        if (_bgmHistory.Count == 0)
        {
            Debug.LogWarning("[AudioManager] 복원할 이전 BGM이 없습니다.", this);
            return;
        }

        BgmPlaybackState previousState = _bgmHistory.Pop();

        if (previousState.clip == null)
            return;

        StartBgmTransition(
            previousState.id,
            previousState.clip,
            previousState.volume,
            previousState.pitch,
            previousState.timeSamples,
            previousState.loop,
            fadeOutDuration,
            fadeInDuration
        );
    }

    private BgmPlaybackState CaptureCurrentBgmState(bool savePlaybackPosition)
    {
        int savedTimeSamples = 0;

        if (savePlaybackPosition && bgmSource.clip != null)
            savedTimeSamples = bgmSource.timeSamples;

        return new BgmPlaybackState
        {
            id = _currentBgmId,
            clip = bgmSource.clip,
            volume = _currentBgmBaseVolume,
            pitch = bgmSource.pitch,
            timeSamples = savedTimeSamples,
            loop = bgmSource.loop,
        };
    }

    private void StartBgmTransition(string id, AudioClip clip, float targetVolume, float pitch, int startTimeSamples, bool loop, float fadeOutDuration, float fadeInDuration)
    {
        if (clip == null)
            return;

        RequestedBgmId = id;

        CancelBgmTransition();

        _bgmTransitionCancellationTokenSource = CancellationTokenSource.CreateLinkedTokenSource(destroyCancellationToken);

        TransitionBgmAsync(
            id,
            clip,
            targetVolume,
            pitch,
            startTimeSamples,
            loop,
            fadeOutDuration,
            fadeInDuration,
            _bgmTransitionCancellationTokenSource.Token
        ).Forget();
    }

    private async UniTaskVoid TransitionBgmAsync(string id, AudioClip clip, float targetVolume, float pitch, int startTimeSamples, bool loop, float fadeOutDuration, float fadeInDuration, CancellationToken cancellationToken)
    {
        if (bgmSource == null)
            return;

        if (bgmSource.isPlaying && bgmSource.clip != null)
        {
            bool fadeOutCompleted = await FadeBgmVolumeAsync(0f, fadeOutDuration, cancellationToken);

            if (!fadeOutCompleted)
                return;
        }

        if (cancellationToken.IsCancellationRequested)
            return;

        bgmSource.Stop();
        bgmSource.clip = clip;
        bgmSource.volume = 0f;
        bgmSource.pitch = pitch;
        bgmSource.spatialBlend = 0f;
        bgmSource.loop = loop;

        if (startTimeSamples > 0 && clip.samples > 0)
        {
            int maximumSample = Mathf.Max(0, clip.samples - 1);
            bgmSource.timeSamples = Mathf.Clamp(startTimeSamples, 0, maximumSample);
        }

        _currentBgmId = id;
        _currentBgmBaseVolume = targetVolume;

        bgmSource.Play();

        await FadeBgmVolumeAsync(targetVolume, fadeInDuration, cancellationToken);
    }

    private async UniTask<bool> FadeBgmVolumeAsync(float targetVolume, float duration, CancellationToken cancellationToken)
    {
        if (bgmSource == null)
            return false;

        if (duration <= 0f)
        {
            bgmSource.volume = targetVolume;
            return true;
        }

        float startVolume = bgmSource.volume;
        float elapsedTime = 0f;

        while (elapsedTime < duration)
        {
            if (cancellationToken.IsCancellationRequested)
                return false;

            elapsedTime += Time.unscaledDeltaTime;

            float progress = Mathf.Clamp01(elapsedTime / duration);
            bgmSource.volume = Mathf.Lerp(startVolume, targetVolume, progress);

            bool canceled = await UniTask
                .Yield(PlayerLoopTiming.Update, cancellationToken)
                .SuppressCancellationThrow();

            if (canceled)
                return false;
        }

        bgmSource.volume = targetVolume;
        return true;
    }

    public void StopBgmFadeOut(float fadeOutDuration = 1f)
    {
        CancelBgmTransition();
        RequestedBgmId = null;

        _bgmTransitionCancellationTokenSource = CancellationTokenSource.CreateLinkedTokenSource(destroyCancellationToken);

        StopBgmFadeOutAsync(fadeOutDuration, _bgmTransitionCancellationTokenSource.Token).Forget();
    }

    private async UniTaskVoid StopBgmFadeOutAsync(float fadeOutDuration, CancellationToken cancellationToken)
    {
        bool fadeCompleted = await FadeBgmVolumeAsync(0f, fadeOutDuration, cancellationToken);

        if (!fadeCompleted)
            return;

        bgmSource.Stop();
        bgmSource.clip = null;
        bgmSource.volume = 0f;

        _currentBgmId = null;
        _currentBgmBaseVolume = 1f;
        _bgmHistory.Clear();
    }

    private void CancelBgmFade()
    {
        if (_bgmFadeCancellationTokenSource == null)
            return;

        _bgmFadeCancellationTokenSource.Cancel();
        _bgmFadeCancellationTokenSource.Dispose();
        _bgmFadeCancellationTokenSource = null;
    }

    public void StopBgm()
    {
        CancelBgmTransition();
        RequestedBgmId = null;

        bgmSource.Stop();
        bgmSource.clip = null;
        bgmSource.volume = 0f;

        _currentBgmId = null;
        _currentBgmBaseVolume = 1f;
        _bgmHistory.Clear();
    }

    private void CancelBgmTransition()
    {
        if (_bgmTransitionCancellationTokenSource == null)
            return;

        _bgmTransitionCancellationTokenSource.Cancel();
        _bgmTransitionCancellationTokenSource.Dispose();
        _bgmTransitionCancellationTokenSource = null;
    }

    public AudioSource PlayAmbient3D(string id, Vector3 position, float minDistance = 3f, float maxDistance = 20f)
    {
        if (!TryGetData(id, out AudioData data)) return null;

        AudioSource source = GetAmbient3DSource(position);

        if (source == null) return null;

        source.Stop();
        source.clip = data.clip;
        source.volume = data.volume;
        source.pitch = data.pitch;
        source.spatialBlend = 1f;
        source.loop = true;
        source.playOnAwake = false;
        source.minDistance = minDistance;
        source.maxDistance = maxDistance;
        source.rolloffMode = AudioRolloffMode.Logarithmic;
        source.dopplerLevel = 0f;
        source.Play();

        if (_isAmbient3DPaused) source.Pause();

        _activeAmbient3DSources.Add(source);

        return source;
    }

    public void StopAmbient3D(AudioSource source)
    {
        if (source == null) return;

        if (!_activeAmbient3DSources.Remove(source)) return;

        source.Stop();
        source.clip = null;
        source.loop = false;
        source.transform.SetParent(transform);
        source.transform.localPosition = Vector3.zero;
        source.gameObject.SetActive(false);

        _ambient3DSourcesPool.Add(source);
    }

    public void StopAllAmbient3D()
    {
        AudioSource[] activeSources = new AudioSource[_activeAmbient3DSources.Count];
        _activeAmbient3DSources.CopyTo(activeSources);

        foreach (AudioSource source in activeSources)
        {
            StopAmbient3D(source);
        }
    }

    public void PauseAllAmbient3D()
    {
        if (_isAmbient3DPaused) return;

        _isAmbient3DPaused = true;

        foreach (AudioSource source in _activeAmbient3DSources)
        {
            if (source == null || !source.isPlaying) continue;
            source.Pause();
        }
    }

    public void ResumeAllAmbient3D()
    {
        if (!_isAmbient3DPaused) return;

        _isAmbient3DPaused = false;

        foreach (AudioSource source in _activeAmbient3DSources)
        {
            if (source == null) continue;

            source.UnPause();
        }
    }

    private AudioSource GetAudioSource(Vector3 position)
    {
        AudioSource source;

        if (_audioSourcesPool.Count > 0)
        {
            int lastIndex = _audioSourcesPool.Count - 1;
            source = _audioSourcesPool[lastIndex];
            _audioSourcesPool.RemoveAt(lastIndex);
        }
        else
        {
            source = Instantiate(
                sfx3DSourcePrefab,
                position,
                Quaternion.identity,
                transform);
        }

        source.transform.position = position;
        source.gameObject.SetActive(true);

        return source;
    }

    private AudioSource GetAmbient3DSource(Vector3 position)
    {
        AudioSource source;

        if (_ambient3DSourcesPool.Count > 0)
        {
            int lastIndex = _ambient3DSourcesPool.Count - 1;
            source = _ambient3DSourcesPool[lastIndex];
            _ambient3DSourcesPool.RemoveAt(lastIndex);
        }
        else
        {
            if (ambient3DSourcePrefab == null)
            {
                Debug.LogError("[AudioManager] Ambient 3D AudioSource 프리팹이 없습니다.", this);
                return null;
            }

            source = Instantiate(ambient3DSourcePrefab, position, Quaternion.identity, transform);
        }

        source.transform.SetParent(transform);
        source.transform.position = position;
        source.gameObject.SetActive(true);

        return source;
    }

    private async UniTaskVoid ReturnWhenFinishedAsync(
        AudioSource source,
        CancellationToken cancellationToken)
    {
        bool canceled = await UniTask
            .WaitUntil(source,
                (state) => state == null || !state.isPlaying,
                cancellationToken: cancellationToken)
            .SuppressCancellationThrow();

        if (canceled || source == null)
            return;

        source.Stop();
        source.clip = null;
        source.gameObject.SetActive(false);

        _audioSourcesPool.Add(source);
    }

    private void RegisterAudioDataSO(AudioDataSO so)
    {
        if (so == null) return;
        so.Initialize();

        foreach (var data in so.audioDatas)
        {
            if (string.IsNullOrWhiteSpace(data.id)) continue;

            if (_audioRegistry.ContainsKey(data.id))
            {
                Debug.LogWarning($"[AudioManager] 중복된 오디오 ID 발견: '{data.id}' (SO: {so.name})", this);
                continue;
            }

            _audioRegistry.Add(data.id, data);
        }
    }

    private async UniTaskVoid LoadAddressableAudioDataAsync()
    {
        IsAddressablesLoaded = false;
        try
        {
            _addressableHandle = Addressables.LoadAssetsAsync<AudioDataSO>(audioDataLabel, null);
            var loadedSOs = await _addressableHandle;

            if (loadedSOs != null)
            {
                foreach (var so in loadedSOs)
                {
                    if (so == null || so == preloadAudioDataSO) continue;
                    RegisterAudioDataSO(so);
                }
            }

            IsAddressablesLoaded = true;
            OnAudioDataLoaded?.Invoke();
            Debug.Log($"[AudioManager] Addressable AudioDataSO 로드 완료 (라벨: '{audioDataLabel}', 총 등록된 사운드 수: {_audioRegistry.Count})");
        }
        catch (Exception ex)
        {
            Debug.LogError($"[AudioManager] Addressable AudioDataSO 로드 중 오류 발생: {ex.Message}", this);
        }
    }

    protected override void OnDestroy()
    {
        if (_addressableHandle.IsValid())
        {
            Addressables.Release(_addressableHandle);
        }

        base.OnDestroy();
    }

    private bool TryGetData(string id, out AudioData data)
    {
        data = default;

        if (string.IsNullOrWhiteSpace(id))
            return false;

        if (!_audioRegistry.TryGetValue(id, out AudioData rawData))
        {
            if (!IsAddressablesLoaded)
            {
                Debug.LogWarning($"[AudioManager] ID를 찾을 수 없거나 아직 Addressables 로딩 중입니다: {id}");
            }
            else
            {
                Debug.LogWarning($"[AudioManager] ID를 찾을 수 없습니다: {id}");
            }
            return false;
        }

        data = rawData.GetRandomizedData();

        if (data.clip == null)
        {
            Debug.LogWarning($"[AudioManager] {id}에 매핑된 AudioClip이 없습니다.");
            return false;
        }

        return true;
    }
}
