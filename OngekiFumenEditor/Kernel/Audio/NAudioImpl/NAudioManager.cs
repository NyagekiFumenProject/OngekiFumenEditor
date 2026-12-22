using Caliburn.Micro;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using OngekiFumenEditor.Kernel.Audio.NAudioImpl.Music;
using OngekiFumenEditor.Kernel.Audio.NAudioImpl.Sound;
using OngekiFumenEditor.Kernel.Audio.NAudioImpl.SoundTouch;
using OngekiFumenEditor.Kernel.Audio.NAudioImpl.Utils;
using OngekiFumenEditor.Properties;
using OngekiFumenEditor.Utils;
using System;
using System.Buffers;
using System.Collections.Generic;
using System.ComponentModel;
using System.ComponentModel.Composition;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace OngekiFumenEditor.Kernel.Audio.NAudioImpl
{
    [Export(typeof(IAudioManager))]
    public class NAudioManager : PropertyChangedBase, IAudioManager
    {
        private const int DefaultSampleRate = 48000;

        private HashSet<WeakReference<IAudioPlayer>> ownAudioPlayerRefs = new();
        private bool enableSoundMultiPlay;
        private int targetSampleRate;
        private bool enableVarspeed;
        private readonly IWavePlayer audioOutputDevice;
        private readonly AudioOutputType audioOutputType;

        private readonly MixingSampleProvider masterMixer;
        private readonly MixingSampleProvider soundMixer;
        private readonly MixingSampleProvider musicMixer;

        private readonly Dictionary<CachedSound, ISampleProvider> cs2providerMap = new();
        private readonly Dictionary<ISampleProvider, CachedSound> provider2csMap = new();

        private readonly VolumeSampleProvider soundVolumeWrapper;
        private readonly VolumeSampleProvider musicVolumeWrapper;

        private VarispeedSampleProvider speedProvider;

        public bool EnableVarspeed => speedProvider is not null;
        public int SpeedCostDelayMs { get; init; }

        public float SoundVolume
        {
            get => soundVolumeWrapper.Volume;
            set
            {
                soundVolumeWrapper.Volume = value;

                AudioSetting.Default.SoundVolume = value;
                AudioSetting.Default.Save();
                NotifyOfPropertyChange(() => SoundVolume);
            }
        }

        public float MusicVolume
        {
            get => musicVolumeWrapper.Volume;
            set
            {
                musicVolumeWrapper.Volume = value;

                AudioSetting.Default.MusicVolume = value;
                AudioSetting.Default.Save();
                NotifyOfPropertyChange(() => MusicVolume);
            }
        }

        public float MusicSpeed
        {
            get => EnableVarspeed ? speedProvider.PlaybackRate : 1;
            set
            {
                if (EnableVarspeed)
                {
                    //we can able to change speed when all player is not playing
                    if (!ownAudioPlayerRefs.Any(x => x.TryGetTarget(out var player) ? player.IsPlaying : false))
                        speedProvider.PlaybackRate = value;
                }
                NotifyOfPropertyChange(() => MusicSpeed);
            }
        }

        public IEnumerable<(string fileExt, string extDesc)> SupportAudioFileExtensionList { get; } = new[] {
            (".mp3","Audio File"),
            (".wav","Audio File"),
            (".acb","Criware Audio File"),
        };

        public NAudioManager()
        {
            audioOutputType = (AudioOutputType)AudioSetting.Default.AudioOutputType;
            enableSoundMultiPlay = AudioSetting.Default.EnableSoundMultiPlay;
            targetSampleRate = ResolveTargetSampleRate(AudioSetting.Default.AudioSampleRate);
            enableVarspeed = AudioSetting.Default.EnableVarspeed;
            SpeedCostDelayMs = enableVarspeed ? AudioSetting.Default.VarspeedReadDurationMs : 0;

            Log.LogDebug($"targetSampleRate: {targetSampleRate}");
            Log.LogDebug($"audioOutputType: {audioOutputType}");
            Log.LogDebug($"enableSoundMultiPlay: {enableSoundMultiPlay}");
            Log.LogDebug($"enableVarspeed: {enableVarspeed}");
            Log.LogDebug($"SpeedCostDelayMs: {SpeedCostDelayMs}");

            try
            {
                audioOutputDevice = audioOutputType switch
                {
                    AudioOutputType.Asio => new AsioOut() { AutoStop = false },
                    AudioOutputType.Wasapi => new WasapiOut(AudioClientShareMode.Shared, 100),
                    AudioOutputType.WaveOut or _ => new WaveOutEvent() { DesiredLatency = 100 },
                };
            }
            catch (Exception e)
            {
                Log.LogError($"Can't create audio output device:{audioOutputType}", e);
                throw;
            }
            Log.LogDebug($"audioOutputDevice: {audioOutputDevice}");

            var format = WaveFormat.CreateIeeeFloatWaveFormat(targetSampleRate, 2);

            masterMixer = new MixingSampleProvider(format);
            masterMixer.ReadFully = true;
            audioOutputDevice.Init(masterMixer);
            audioOutputDevice.Play();

            //setup sound
            soundMixer = new MixingSampleProvider(format);
            soundMixer.ReadFully = true;
            soundMixer.MixerInputEnded += SoundMixer_MixerInputEnded;
            soundVolumeWrapper = new VolumeSampleProvider(soundMixer);
            masterMixer.AddMixerInput(soundVolumeWrapper);
            SoundVolume = AudioSetting.Default.SoundVolume;

            //setup music
            musicMixer = new MixingSampleProvider(format);
            musicMixer.ReadFully = true;
            if (enableVarspeed)
            {
                speedProvider = new VarispeedSampleProvider(musicMixer, SpeedCostDelayMs, new SoundTouchProfile(true, false));
                musicVolumeWrapper = new VolumeSampleProvider(speedProvider);
            }
            else
            {
                musicVolumeWrapper = new VolumeSampleProvider(musicMixer);
            }
            masterMixer.AddMixerInput(musicVolumeWrapper);
            MusicVolume = AudioSetting.Default.MusicVolume;

            Log.LogInfo($"Audio implement will use {GetType()}");
        }

        private static int ResolveTargetSampleRate(int configuredSampleRate)
        {
            if (configuredSampleRate != -1)
                return configuredSampleRate;

            if (!((App.Current as App)?.IsGUIMode ?? false))
                return DefaultSampleRate;

            var detectedSampleRate = GetDefaultRenderDeviceSampleRate(out var isFallback);
            if (isFallback)
                return SaveTargetSampleRate(detectedSampleRate);

            var message = string.Format(Resources.AudioSampleRateAutoDetectConfirm, detectedSampleRate);
            var result = System.Windows.MessageBox.Show(
                message,
                Resources.AudioOption,
                System.Windows.MessageBoxButton.YesNo,
                System.Windows.MessageBoxImage.Question,
                System.Windows.MessageBoxResult.Yes);

            var sampleRate = result == System.Windows.MessageBoxResult.Yes ? detectedSampleRate : DefaultSampleRate;
            return SaveTargetSampleRate(sampleRate);
        }

        private static int SaveTargetSampleRate(int sampleRate)
        {
            AudioSetting.Default.AudioSampleRate = sampleRate;
            AudioSetting.Default.Save();
            Log.LogInfo($"AudioSampleRate was auto configured to {sampleRate}");
            return sampleRate;
        }

        private static int GetDefaultRenderDeviceSampleRate(out bool isFallback)
        {
            try
            {
                isFallback = false;
                using var enumerator = new MMDeviceEnumerator();
                using var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                using var audioClient = device.AudioClient;
                return audioClient.MixFormat.SampleRate;
            }
            catch (Exception e)
            {
                Log.LogError("Can't get default audio device sample rate.", e);
                isFallback = true;
                System.Windows.MessageBox.Show(
                    string.Format(Resources.AudioSampleRateAutoDetectFailedUseDefault, DefaultSampleRate),
                    Resources.Warning,
                    System.Windows.MessageBoxButton.OK,
                    System.Windows.MessageBoxImage.Warning);
                return DefaultSampleRate;
            }
        }

        private void SoundMixer_MixerInputEnded(object sender, SampleProviderEventArgs e)
        {
            RemoveSoundMixerInput(e.SampleProvider, false);
        }

        public void PlaySound(CachedSound sound, float volume, TimeSpan init)
        {
            if (!enableSoundMultiPlay)
            {
                //stop previous
                if (cs2providerMap.TryGetValue(sound, out var prevProvider))
                    RemoveSoundMixerInput(prevProvider, true);
            }

            ISampleProvider provider = new VolumeSampleProvider(new CachedSoundSampleProvider(sound))
            {
                Volume = volume
            };
            if (init.TotalMilliseconds != 0)
            {
                provider = new OffsetSampleProvider(provider)
                {
                    SkipOver = init
                };
            }

            AddSoundMixerInput(provider, sound);
        }

        public void AddSoundMixerInput(ISampleProvider input, CachedSound cachedSound)
        {
            if (!enableSoundMultiPlay)
            {
                cs2providerMap[cachedSound] = input;
                provider2csMap[input] = cachedSound;
            }

            soundMixer.AddMixerInput(input);
        }

        /// <summary>
        ///
        /// </summary>
        /// <param name="input"></param>
        /// <param name="mixerRemove">mixer是否需要调用RemoveMixerInput()</param>
        public void RemoveSoundMixerInput(ISampleProvider input, bool mixerRemove)
        {
            if (mixerRemove)
                soundMixer.RemoveMixerInput(input);

            if (!enableSoundMultiPlay)
            {
                if (provider2csMap.TryGetValue(input, out var cachedSound))
                    cs2providerMap.Remove(cachedSound);
                provider2csMap.Remove(input);
            }
        }

        public async Task<IAudioPlayer> LoadAudioAsync(string filePath, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (string.IsNullOrWhiteSpace(filePath))
                return null;

            if (filePath.EndsWith(".acb", StringComparison.OrdinalIgnoreCase))
            {
                filePath = await AcbConverter.ConvertAcbFileToWavFile(filePath, cancellationToken);
                if (filePath is null)
                    return null;
            }

            cancellationToken.ThrowIfCancellationRequested();

            // ASIO 不实现 IWavePosition；新播放器依赖设备播放位置，因此 ASIO 继续使用旧实现。
            if (audioOutputType != AudioOutputType.Asio && audioOutputDevice is IWavePosition)
            {
                var player = new DefaultMusicPlayer_new(musicMixer, this);
                Log.LogInfo($"Music player implementation: {player.GetType().Name}");
                ownAudioPlayerRefs.Add(new WeakReference<IAudioPlayer>(player));
                await player.Load(filePath, targetSampleRate, cancellationToken);
                return player;
            }

            {
                var player = new DefaultMusicPlayer(musicMixer, this);
                Log.LogInfo($"Music player implementation: {player.GetType().Name}");
                ownAudioPlayerRefs.Add(new WeakReference<IAudioPlayer>(player));
                await player.Load(filePath, targetSampleRate, cancellationToken);
                return player;
            }
        }

        public async Task<ISoundPlayer> LoadSoundAsync(string filePath)
        {
            Log.LogInfo($"Load sound file: {filePath}");

            using var processedProvider = await AudioCompatibilizer.OpenSampleProvider(filePath, targetSampleRate);

            return new NAudioSoundPlayer(new CachedSound(processedProvider), this);
        }

        public async Task<TimeSpan> GetAudioDurationAsync(string filePath, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (string.IsNullOrWhiteSpace(filePath))
                return default;

            if (await TryReadDurationFromHeaderAsync(filePath, cancellationToken) is { } headerDuration)
                return headerDuration;

            // 兜底：与旧行为一致（整曲解码），任何格式都不会退化
            using var audio = await LoadAudioAsync(filePath, cancellationToken);
            return audio?.Duration ?? default;
        }

        /// <summary>
        /// 从文件头/帧索引取时长，不做整曲解码。取不到（未知格式、坏文件）返回 null，由调用方回退。
        /// </summary>
        private static async Task<TimeSpan?> TryReadDurationFromHeaderAsync(string filePath, CancellationToken cancellationToken)
        {
            try
            {
                if (filePath.EndsWith(".acb", StringComparison.OrdinalIgnoreCase))
                {
                    // acb 先转 wav（结果有落盘缓存），再读 wav 头
                    filePath = await AcbConverter.ConvertAcbFileToWavFile(filePath, cancellationToken);
                    if (string.IsNullOrEmpty(filePath))
                        return null;
                }

                cancellationToken.ThrowIfCancellationRequested();

                if (filePath.EndsWith(".wav", StringComparison.OrdinalIgnoreCase))
                {
                    using var reader = new WaveFileReader(filePath);
                    return reader.TotalTime;
                }

                if (filePath.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase))
                {
                    using var reader = new Mp3FileReader(filePath);
                    return reader.TotalTime;
                }

                return null;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception e)
            {
                Log.LogWarn($"Can't read audio duration from header ({filePath}), fallback to full decode : {e.Message}");
                return null;
            }
        }

        public void Dispose()
        {
            Log.LogDebug("call DefaultAudioManager.Dispose()");
            foreach (var weakRef in ownAudioPlayerRefs)
            {
                if (weakRef.TryGetTarget(out var player))
                    player?.Dispose();
            }
            ownAudioPlayerRefs.Clear();
            audioOutputDevice?.Dispose();
        }

        public ILoopHandle PlayLoopSound(CachedSound sound, float volume, TimeSpan init)
        {
            if (!enableSoundMultiPlay)
            {

            }

            ISampleProvider provider = new LoopableProvider(new CachedSoundSampleProvider(sound));

            if (init.TotalMilliseconds != 0)
            {
                provider = new OffsetSampleProvider(provider)
                {
                    SkipOver = init
                };
            }

            var handle = new NAudioLoopHandle(new VolumeSampleProvider(provider));
            handle.Volume = volume;

            //add to mixer
            AddSoundMixerInput(handle.Provider, sound);

            //Log.LogDebug($"handle hashcode = {handle.GetHashCode()}");
            return handle;
        }

        public void StopLoopSound(ILoopHandle h)
        {
            if (h is not NAudioLoopHandle handle)
                return;

            //Log.LogDebug($"handle hashcode = {handle.GetHashCode()}");
            RemoveSoundMixerInput(handle.Provider, true);
        }

        public void Reposition()
        {
            speedProvider?.Reposition();
        }

        /// <summary>
        /// 读取输出设备当前已播放的字节位置。仅支持实现 <see cref="IWavePosition"/> 的后端。
        /// </summary>
        internal bool TryGetOutputPosition(out long position, out WaveFormat format)
        {
            if (audioOutputDevice is IWavePosition wavePosition)
            {
                position = wavePosition.GetPosition();
                format = wavePosition.OutputWaveFormat;
                return true;
            }

            position = 0;
            format = null;
            return false;
        }
    }
}
