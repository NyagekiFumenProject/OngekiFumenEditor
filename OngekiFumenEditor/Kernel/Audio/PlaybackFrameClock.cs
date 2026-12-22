using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace OngekiFumenEditor.Kernel.Audio
{
    /// <summary>
    /// VSync frame-step Phase-Locked Loop (PLL) anchored to <see cref="IAudioPlayer.CurrentTime"/>.
    /// <para>
    /// Under <c>PresentMode.Fifo</c> (VSync), each presented frame is displayed on one distinct
    /// consecutive monitor refresh (e.g. 16.667 ms @ 60 Hz, 6.944 ms @ 144 Hz), even when CPU/GPU
    /// completion time varies by several milliseconds (such as during a WPF <c>SceneMiss</c> or
    /// DXGI swapchain queue refill). Advancing visual playback time by exact display refresh steps
    /// with a tiny bounded proportional drift correction (+/-0.25 ms/frame max) completely eliminates
    /// boundary-flip twitches (33.3 ms jump -> 0.0 ms freeze) while staying permanently locked to
    /// hardware audio time with zero perceptible speed distortion.
    /// </para>
    /// <para>
    /// Also caches a single timestamp per presented host frame so chart and waveform views render
    /// from the exact same time snapshot (0.00 ms inter-view skew).
    /// </para>
    /// </summary>
    internal sealed class PlaybackFrameClock
    {
        private const double HardRelockDriftMs = 80.0;
        private const double BackwardSeekThresholdMs = 5.0;
        private const double PllGain = 0.025;
        private const double MaxCorrectionMsPerFrame = 0.25;
        private const double MaxRelativeCorrection = 0.015; // <= 1.5% speed variance

        private bool hasState;
        private TimeSpan visualTime;
        private TimeSpan lastRawAudioTime;
        private double lastPlaybackSpeed;
        private long lastSampleQpc;
        private long lastHostFrameCount;

        private bool hasCachedHostFrame;
        private long cachedHostFrameCount;
        private TimeSpan cachedFrameTime;
        private IAudioPlayer cachedAudioPlayer;

        public void Reset()
        {
            hasState = false;
            visualTime = TimeSpan.Zero;
            lastRawAudioTime = TimeSpan.Zero;
            lastPlaybackSpeed = 1.0;
            lastSampleQpc = 0;
            lastHostFrameCount = -1;
            hasCachedHostFrame = false;
            cachedHostFrameCount = -1;
            cachedFrameTime = TimeSpan.Zero;
            cachedAudioPlayer = null;
        }

        public TimeSpan SampleForHostFrame(
            IAudioPlayer audioPlayer,
            double playbackSpeed,
            bool isVSyncActive,
            bool hasHostFrame,
            long hostFrameCount)
        {
            if (audioPlayer is null)
                return TimeSpan.Zero;

            if (hasHostFrame &&
                hasCachedHostFrame &&
                cachedHostFrameCount == hostFrameCount &&
                ReferenceEquals(cachedAudioPlayer, audioPlayer))
            {
                return cachedFrameTime;
            }

            if (!ReferenceEquals(cachedAudioPlayer, audioPlayer))
                Reset();

            var rawAudioTime = audioPlayer.CurrentTime;
            var maxDuration = audioPlayer.Duration;
            TimeSpan result;

            if (isVSyncActive &&
                hasHostFrame &&
                Stopwatch.IsHighResolution &&
                TryGetDwmVBlankTiming(out _, out var qpcRefreshPeriod))
            {
                var refreshPeriodSeconds = qpcRefreshPeriod / (double)Stopwatch.Frequency;
                result = AdvanceVSyncFrame(
                    rawAudioTime,
                    playbackSpeed,
                    maxDuration,
                    refreshPeriodSeconds,
                    Stopwatch.GetTimestamp(),
                    Stopwatch.Frequency,
                    hostFrameCount);
            }
            else
            {
                result = ClampDuration(rawAudioTime, maxDuration);
                hasState = false;
                lastRawAudioTime = rawAudioTime;
            }

            if (hasHostFrame)
            {
                hasCachedHostFrame = true;
                cachedHostFrameCount = hostFrameCount;
                cachedFrameTime = result;
                cachedAudioPlayer = audioPlayer;
            }

            return result;
        }

        /// <summary>
        /// Advances the VSync PLL by one presented frame step, with bounded gentle pull toward
        /// <paramref name="rawAudioTime"/> and immediate hard re-lock on seeks, loops, speed
        /// changes, or multi-frame stalls.
        /// </summary>
        internal TimeSpan AdvanceVSyncFrame(
            TimeSpan rawAudioTime,
            double playbackSpeed,
            TimeSpan maxDuration,
            double refreshPeriodSeconds,
            long qpcNow,
            long qpcFrequency,
            long hostFrameCount)
        {
            var clampedRaw = ClampDuration(rawAudioTime, maxDuration);
            if (!(refreshPeriodSeconds > 0.002 && refreshPeriodSeconds < 0.05) ||
                qpcFrequency <= 0 ||
                !double.IsFinite(playbackSpeed) ||
                playbackSpeed <= 0)
            {
                Reset();
                return clampedRaw;
            }

            var hostFrameDelta = hasState ? hostFrameCount - lastHostFrameCount : 0;
            var rawDeltaMs = hasState ? (rawAudioTime - lastRawAudioTime).TotalMilliseconds : 0.0;
            var wallDeltaSeconds = hasState && qpcNow >= lastSampleQpc
                ? (qpcNow - lastSampleQpc) / (double)qpcFrequency
                : 0.0;

            var mustRelock =
                !hasState ||
                hostFrameDelta <= 0 ||
                hostFrameDelta > 4 ||
                Math.Abs(playbackSpeed - lastPlaybackSpeed) > 1e-4 ||
                rawDeltaMs < -BackwardSeekThresholdMs ||
                wallDeltaSeconds > 0.25;

            if (mustRelock)
            {
                visualTime = clampedRaw;
                hasState = true;
                lastRawAudioTime = rawAudioTime;
                lastPlaybackSpeed = playbackSpeed;
                lastSampleQpc = qpcNow;
                lastHostFrameCount = hostFrameCount;
                return visualTime;
            }

            // Normally 1 presented frame == 1 monitor refresh (including 21ms/11ms SceneMiss pairs,
            // 31ms/2ms DXGI 2-buffer swapchain pairs, and 5ms queue refill bursts where total frames
            // still equal total hardware VBlanks). Only step >1 VBlank if either hostFrameDelta > 1
            // (e.g. LimitFPS < display refresh) or a multi-frame wall stall (>= 3.5 VBlanks) occurs.
            var stepVBlanks = hostFrameDelta;
            if (wallDeltaSeconds >= refreshPeriodSeconds * 3.5)
            {
                var wallVBlanks = (long)Math.Round(wallDeltaSeconds / refreshPeriodSeconds);
                if (wallVBlanks > stepVBlanks)
                    stepVBlanks = wallVBlanks;
            }

            var predicted = visualTime + TimeSpan.FromSeconds(stepVBlanks * refreshPeriodSeconds * playbackSpeed);
            var driftMs = (clampedRaw - predicted).TotalMilliseconds;

            if (Math.Abs(driftMs) > HardRelockDriftMs)
            {
                visualTime = clampedRaw;
            }
            else
            {
                var maxPullMs = Math.Min(MaxCorrectionMsPerFrame, refreshPeriodSeconds * 1000.0 * MaxRelativeCorrection);
                var pullMs = Math.Clamp(driftMs * PllGain, -maxPullMs, maxPullMs);
                var next = ClampDuration(predicted + TimeSpan.FromMilliseconds(pullMs), maxDuration);
                if (next < visualTime)
                    next = visualTime;
                visualTime = next;
            }

            lastRawAudioTime = rawAudioTime;
            lastPlaybackSpeed = playbackSpeed;
            lastSampleQpc = qpcNow;
            lastHostFrameCount = hostFrameCount;
            return visualTime;
        }

        private static TimeSpan ClampDuration(TimeSpan time, TimeSpan maxDuration)
        {
            if (time < TimeSpan.Zero)
                return TimeSpan.Zero;
            if (maxDuration > TimeSpan.Zero && time > maxDuration)
                return maxDuration;
            return time;
        }

        internal static bool TryGetDwmVBlankTiming(out long qpcVBlank, out long qpcRefreshPeriod)
        {
            qpcVBlank = 0;
            qpcRefreshPeriod = 0;

            if (!OperatingSystem.IsWindows())
                return false;

            try
            {
                var info = new DWM_TIMING_INFO
                {
                    cbSize = (uint)Marshal.SizeOf<DWM_TIMING_INFO>()
                };
                if (DwmGetCompositionTimingInfo(IntPtr.Zero, ref info) != 0)
                    return false;

                if (info.qpcRefreshPeriod == 0 || info.qpcRefreshPeriod > (ulong)long.MaxValue ||
                    info.qpcVBlank == 0 || info.qpcVBlank > (ulong)long.MaxValue)
                {
                    return false;
                }

                qpcVBlank = (long)info.qpcVBlank;
                qpcRefreshPeriod = (long)info.qpcRefreshPeriod;
                return true;
            }
            catch
            {
                return false;
            }
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmGetCompositionTimingInfo(IntPtr hwnd, ref DWM_TIMING_INFO pTimingInfo);

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct UNSIGNED_RATIO
        {
            public uint uiNumerator;
            public uint uiDenominator;
        }

        // Exact 292-byte Windows SDK dwmapi.h layout (#include <pshpack1.h>).
        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct DWM_TIMING_INFO
        {
            public uint cbSize;
            public UNSIGNED_RATIO rateRefresh;
            public ulong qpcRefreshPeriod;
            public UNSIGNED_RATIO rateCompose;
            public ulong qpcVBlank;
            public ulong cRefresh;
            public uint cDXRefresh;
            public ulong qpcCompose;
            public ulong cFrame;
            public uint cDXPresent;
            public ulong cRefreshFrame;
            public ulong cFrameSubmitted;
            public uint cDXPresentSubmitted;
            public ulong cFrameConfirmed;
            public uint cDXPresentConfirmed;
            public ulong cRefreshConfirmed;
            public uint cDXRefreshConfirmed;
            public ulong cFramesLate;
            public uint cFramesOutstanding;
            public ulong cFrameDisplayed;
            public ulong qpcFrameDisplayed;
            public ulong cRefreshFrameDisplayed;
            public ulong cFrameComplete;
            public ulong qpcFrameComplete;
            public ulong cFramePending;
            public ulong qpcFramePending;
            public ulong cFramesDisplayed;
            public ulong cFramesComplete;
            public ulong cFramesPending;
            public ulong cFramesAvailable;
            public ulong cFramesDropped;
            public ulong cFramesMissed;
            public ulong cRefreshNextDisplayed;
            public ulong cRefreshNextPresented;
            public ulong cRefreshesDisplayed;
            public ulong cRefreshesPresented;
            public ulong cRefreshStarted;
            public ulong cPixelsReceived;
            public ulong cPixelsDrawn;
            public ulong cBuffersEmpty;
        }
    }
}
