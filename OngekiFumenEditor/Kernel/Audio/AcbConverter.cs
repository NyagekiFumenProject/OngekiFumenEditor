using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DereTore.Exchange.Archive.ACB;
using DereTore.Exchange.Audio.HCA;
using OngekiFumenEditor.Utils;

namespace OngekiFumenEditor.Kernel.Audio;

public static class AcbConverter
{
    private const int DecodeBufferSize = 262_144;
    private const int MinimumValidWavBytes = 44;

    private sealed class InFlightConversion
    {
        public readonly CancellationTokenSource Cts = new();
        public Task<string> Task;
        public int Waiters;
    }

    private static readonly object locker = new();
    private static readonly Dictionary<string, InFlightConversion> inFlightConversions = new(StringComparer.OrdinalIgnoreCase);

    private static bool IsValidCachedWav(string path)
    {
        try
        {
            var info = new FileInfo(path);
            return info.Exists && info.Length > MinimumValidWavBytes;
        }
        catch
        {
            return false;
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
            // Ignore cleanup failure on temporary files.
        }
    }

    private static void DecodeHca(Stream hcaDataStream, Stream waveStream, DecodeParams decodeParams, CancellationToken cancellationToken)
    {
        using var hcaStream = new OneWayHcaAudioStream(hcaDataStream, decodeParams, true);
        var buffer = ArrayPool<byte>.Shared.Rent(DecodeBufferSize);
        try
        {
            int read;
            while ((read = hcaStream.Read(buffer, 0, buffer.Length)) > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                waveStream.Write(buffer, 0, read);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static void ProcessAllBinaries(
        uint acbFormatVersion,
        string extractFilePath,
        Afs2Archive archive,
        Stream dataStream,
        CancellationToken cancellationToken)
    {
        var tempWritePath = $"{extractFilePath}.{Guid.NewGuid():N}.tmp";
        var decodedAny = false;

        try
        {
            foreach (var entry in archive.Files)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var record = entry.Value;
                var len = (int)record.FileLength;
                var buffer = ArrayPool<byte>.Shared.Rent(len);
                try
                {
                    dataStream.Seek(record.FileOffsetAligned, SeekOrigin.Begin);
                    var read = dataStream.Read(buffer, 0, len);
                    using var fileData = new MemoryStream(buffer, 0, read, writable: false);

                    if (HcaReader.IsHcaStream(fileData))
                    {
                        Log.LogDebug(string.Format("Processing {0} AFS: #{1} (offset={2} size={3})...   ", acbFormatVersion,
                            record.CueId, record.FileOffsetAligned, record.FileLength));

                        try
                        {
                            using (var fs = new FileStream(tempWritePath, FileMode.Create, FileAccess.Write, FileShare.None, DecodeBufferSize, FileOptions.SequentialScan))
                            {
                                DecodeHca(fileData, fs, DecodeParams.Default, cancellationToken);
                            }

                            decodedAny = true;
                            Log.LogDebug("decoded");
                        }
                        catch (OperationCanceledException)
                        {
                            TryDeleteFile(tempWritePath);
                            throw;
                        }
                        catch (Exception ex)
                        {
                            TryDeleteFile(tempWritePath);
                            decodedAny = false;

                            Log.LogDebug(ex.ToString());

                            if (ex.InnerException != null)
                            {
                                Log.LogDebug("Details:");
                                Log.LogDebug(ex.InnerException.ToString());
                            }
                        }
                    }
                    else
                    {
                        Log.LogDebug("skipped (not HCA)");
                    }
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(buffer);
                }
            }

            cancellationToken.ThrowIfCancellationRequested();

            if (decodedAny && File.Exists(tempWritePath))
            {
                File.Move(tempWritePath, extractFilePath, overwrite: true);
            }
        }
        finally
        {
            TryDeleteFile(tempWritePath);
        }
    }

    private static string BuildCacheFilePath(string filePath)
    {
        var tempFolder = TempFileHelper.GetTempFolderPath(prefix: "decodeAcbFiles", random: false);
        // The old basename-only key made two different ACB files named, for
        // example, "music.acb" share one decoded WAV.  Include the canonical
        // source path and basic file identity in the cache key so a cache hit
        // always belongs to this version of this input file.
        var fullPath = Path.GetFullPath(filePath);
        long fileLength = 0;
        long lastWriteTicks = 0;
        try
        {
            var fileInfo = new FileInfo(fullPath);
            if (fileInfo.Exists)
            {
                fileLength = fileInfo.Length;
                lastWriteTicks = fileInfo.LastWriteTimeUtc.Ticks;
            }
        }
        catch
        {
            // AcbFile.FromFile below reports the actual input error.
        }

        var cacheIdentity = $"{fullPath}\0{fileLength}\0{lastWriteTicks}";
        var cacheKey = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(cacheIdentity)));
        return Path.Combine(tempFolder, $"{Path.GetFileNameWithoutExtension(filePath)}.{cacheKey}.wav");
    }

    private static string ConvertAcbCore(string filePath, string tempAwbFilePath, InFlightConversion entry)
    {
        try
        {
            var cancellationToken = entry.Cts.Token;
            cancellationToken.ThrowIfCancellationRequested();

            using var acb = AcbFile.FromFile(filePath);
            var awb = acb.InternalAwb ?? acb.ExternalAwb;

            using var awbStream = awb == acb.InternalAwb ? acb.Stream : File.OpenRead(awb.FileName);
            ProcessAllBinaries(acb.FormatVersion, tempAwbFilePath, awb, awbStream, cancellationToken);
            if (!IsValidCachedWav(tempAwbFilePath))
            {
                Log.LogError($"Load acb file failed : decoded wav was not produced for {filePath}");
                return null;
            }

            Log.LogInfo($"generate new: {tempAwbFilePath}");
            return tempAwbFilePath;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception e)
        {
            Log.LogError($"Load acb file failed : {e.Message}");
            return null;
        }
        finally
        {
            lock (locker)
            {
                if (inFlightConversions.TryGetValue(tempAwbFilePath, out var current) && ReferenceEquals(current, entry))
                    inFlightConversions.Remove(tempAwbFilePath);
            }
        }
    }

    public static async Task<string> ConvertAcbFileToWavFile(string filePath, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        string tempAwbFilePath;
        InFlightConversion entry;

        lock (locker)
        {
            tempAwbFilePath = BuildCacheFilePath(filePath);
            Log.LogInfo($"Extract .acb to .wav and load the later , acb file path : {tempAwbFilePath}");

            if (IsValidCachedWav(tempAwbFilePath))
            {
                Log.LogInfo($"use cache file: {tempAwbFilePath}");
                return tempAwbFilePath;
            }

            if (inFlightConversions.TryGetValue(tempAwbFilePath, out entry))
            {
                entry.Waiters++;
            }
            else
            {
                entry = new InFlightConversion { Waiters = 1 };
                inFlightConversions[tempAwbFilePath] = entry;
                var localEntry = entry;
                // 整段 ACB 读取与同步 HCA 解码在后台线程一次性完成，避免在 UI 同步上下文里
                // 逐块 await 导致上千次 Dispatcher 往返。
                entry.Task = Task.Run(() => ConvertAcbCore(filePath, tempAwbFilePath, localEntry));
            }
        }

        try
        {
            return await entry.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            lock (locker)
            {
                entry.Waiters--;
                if (entry.Waiters <= 0 && !entry.Task.IsCompleted)
                    entry.Cts.Cancel();
            }
        }
    }
}
