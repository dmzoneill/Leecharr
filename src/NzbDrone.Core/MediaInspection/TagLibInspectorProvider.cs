// Copyright (c) FeedItOut. All rights reserved.

using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using NLog;

namespace NzbDrone.Core.MediaInspection;

[System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
public class TagLibInspectorProvider : IMediaInspectorProvider
{
    private static readonly Logger StaticLogger = LogManager.GetCurrentClassLogger();
    private readonly Logger logger = LogManager.GetCurrentClassLogger();

    public string ProviderId => "TagLib";

    public string DisplayName => "TagLib# & Pure EBML (Pure .NET)";

    public string Version => typeof(TagLib.File).Assembly.GetName().Version?.ToString() ?? "2.3.0";

    public string Description => "Pure managed C# metadata inspector combining TagLibSharp with custom high-speed EBML header parsers. Zero native CLI dependencies.";

    public bool IsAvailable => true;

    public MediaInspectorCapabilities Capabilities { get; } = new()
    {
        SupportsDolbyVision = true,
        SupportsHdr10Plus = true,
        SupportsEac3Atmos = true,
        SupportsTrueHd = true,
        SupportsDtsX = true,
        SupportsSubtitleTracks = true,
        SupportsAudioStreamTracks = true,
        SupportsVideoStreamTracks = true,
        SupportsChapters = false,
        SupportsVideoThumbnails = false,
        SupportsPureManagedStreams = true,
    };

    public Task<MediaInspectorHealthCheckResult> ProbeHealthAsync(CancellationToken cancellationToken = default)
    {
        return Task.FromResult(new MediaInspectorHealthCheckResult
        {
            IsHealthy = true,
            StatusMessage = "TagLib# and pure EBML managed inspectors are operational.",
            DependencyChecks = new List<string>
            {
                "TagLibSharp .NET assembly: Loaded & Ready",
                "Pure EBML & container stream parsers: Operational"
            },
        });
    }

    public Task<MediaContainerInfo> InspectMediaAsync(string mediaPath, CancellationToken cancellationToken = default)
    {
        return Task.FromResult(this.InspectFile(mediaPath));
    }

    public MediaContainerInfo InspectFile(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return null;
        }

        try
        {
            MediaContainerInfo info;
            using (var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                info = this.Inspect(stream, Path.GetFileName(filePath));
            }

            if (info == null)
            {
                info = InspectByFileName(Path.GetFileName(filePath)) ?? new MediaContainerInfo();
            }

            // Enrich with TagLib# if possible
            if (info.ContainerFormat != "ISO")
            {
                try
                {
                    using var fileAbstraction = new NonExclusiveFileAbstraction(filePath);
                    using var tagFile = TagLib.File.Create(fileAbstraction);
                    if (tagFile.Properties != null)
                    {
                        if (tagFile.Properties.VideoWidth > 0 && info.Width == 0)
                        {
                            info.Width = tagFile.Properties.VideoWidth;
                        }

                        if (tagFile.Properties.VideoHeight > 0 && info.Height == 0)
                        {
                            info.Height = tagFile.Properties.VideoHeight;
                        }

                        if (tagFile.Properties.Duration.TotalSeconds > 0 && info.DurationSeconds == 0)
                        {
                            info.DurationSeconds = tagFile.Properties.Duration.TotalSeconds;
                        }

                        if (tagFile.Properties.AudioChannels > 0 && string.IsNullOrEmpty(info.AudioChannels))
                        {
                            info.AudioChannels = FormatAudioChannels(tagFile.Properties.AudioChannels);
                        }

                        if (tagFile.Properties.AudioSampleRate > 0 && info.AudioSampleRate == 0)
                        {
                            info.AudioSampleRate = tagFile.Properties.AudioSampleRate;
                        }

                        if (tagFile.Properties.BitsPerSample > 0 && info.AudioBitDepth == 0)
                        {
                            info.AudioBitDepth = tagFile.Properties.BitsPerSample;
                        }

                        if (tagFile.Properties.Codecs != null)
                        {
                            foreach (var codec in tagFile.Properties.Codecs)
                            {
                                if (codec.MediaTypes.HasFlag(TagLib.MediaTypes.Video) && string.IsNullOrEmpty(info.VideoCodec))
                                {
                                    info.VideoCodec = codec.Description;
                                }
                                else if (codec.MediaTypes.HasFlag(TagLib.MediaTypes.Audio))
                                {
                                    var codecChannels = (codec as TagLib.IAudioCodec)?.AudioChannels ?? 0;
                                    var formattedChannels = codecChannels > 0 ? FormatAudioChannels(codecChannels) : null;
                                    ApplyAudioCodec(info, codec.Description, formattedChannels);
                                }
                            }
                        }

                        if (string.IsNullOrEmpty(info.Resolution) && info.Width > 0)
                        {
                            ApplyResolution(info, info.Width, info.Height);
                        }
                    }

                    if (tagFile.Tag != null)
                    {
                        if (tagFile.Tag.Track > 0 && info.Track == 0)
                        {
                            info.Track = (int)tagFile.Tag.Track;
                        }

                        if (tagFile.Tag.TrackCount > 0 && info.TrackCount == 0)
                        {
                            info.TrackCount = (int)tagFile.Tag.TrackCount;
                        }

                        if (tagFile.Tag.Disc > 0 && info.Disc == 0)
                        {
                            info.Disc = (int)tagFile.Tag.Disc;
                        }

                        if (tagFile.Tag.DiscCount > 0 && info.DiscCount == 0)
                        {
                            info.DiscCount = (int)tagFile.Tag.DiscCount;
                        }

                        if (!string.IsNullOrWhiteSpace(tagFile.Tag.Title) && string.IsNullOrEmpty(info.Title))
                        {
                            info.Title = tagFile.Tag.Title.Trim();
                        }

                        if (!string.IsNullOrWhiteSpace(tagFile.Tag.FirstPerformer) && string.IsNullOrEmpty(info.Artist))
                        {
                            info.Artist = tagFile.Tag.FirstPerformer.Trim();
                        }
                        else if (!string.IsNullOrWhiteSpace(tagFile.Tag.FirstAlbumArtist) && string.IsNullOrEmpty(info.Artist))
                        {
                            info.Artist = tagFile.Tag.FirstAlbumArtist.Trim();
                        }

                        if (!string.IsNullOrWhiteSpace(tagFile.Tag.Album) && string.IsNullOrEmpty(info.Album))
                        {
                            info.Album = tagFile.Tag.Album.Trim();
                        }

                        if (tagFile.Tag.Pictures?.Length > 0)
                        {
                            foreach (var pic in tagFile.Tag.Pictures)
                            {
                                if (pic?.Data?.Data?.Length > 0)
                                {
                                    info.Pictures.Add(pic.Data.Data);
                                    if (info.PictureData == null)
                                    {
                                        info.PictureData = pic.Data.Data;
                                    }
                                }
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    this.logger.Debug(ex, "TagLib file inspection fallback skipped for {0}", filePath);
                }
            }

            ApplyFilenameHints(info, Path.GetFileName(filePath));

            return info;
        }
        catch (Exception ex)
        {
            this.logger.Error(ex, "TagLib inspector failed on file {0}", filePath);
            return InspectByFileName(Path.GetFileName(filePath));
        }
    }

    public MediaContainerInfo Inspect(Stream stream, string fileName = "")
    {
        if (stream == null || !stream.CanRead)
        {
            return InspectByFileName(fileName);
        }

        byte[] header;
        int bytesRead;

        if (!stream.CanSeek)
        {
            using var ms = new MemoryStream();
            var buf = new byte[4096];
            int read;
            var totalRead = 0;
            while (totalRead < 65536 && (read = stream.Read(buf, 0, Math.Min(buf.Length, 65536 - totalRead))) > 0)
            {
                ms.Write(buf, 0, read);
                totalRead += read;
            }

            header = ms.ToArray();
            bytesRead = header.Length;
        }
        else
        {
            var len = Math.Min(65536, stream.Length);
            header = new byte[len];
            var originalPos = stream.Position;
            stream.Seek(0, SeekOrigin.Begin);
            bytesRead = stream.Read(header, 0, header.Length);
            stream.Seek(originalPos, SeekOrigin.Begin);
        }

        if (bytesRead < 4)
        {
            return InspectByFileName(fileName);
        }

        // 1. Check MKV / WebM (EBML: 0x1A 0x45 0xDF 0xA3)
        if (header[0] == 0x1A && header[1] == 0x45 && header[2] == 0xDF && header[3] == 0xA3)
        {
            return InspectMatroska(stream, header, fileName);
        }

        // 2. Check MP4 / MOV / M4V ('ftyp', 'moov', 'mdat', 'free', 'skip', 'wide' at offset 4)
        if (bytesRead >= 8 && (
            (header[4] == 'f' && header[5] == 't' && header[6] == 'y' && header[7] == 'p') ||
            (header[4] == 'm' && header[5] == 'o' && header[6] == 'o' && header[7] == 'v') ||
            (header[4] == 'm' && header[5] == 'd' && header[6] == 'a' && header[7] == 't') ||
            (header[4] == 'f' && header[5] == 'r' && header[6] == 'e' && header[7] == 'e') ||
            (header[4] == 's' && header[5] == 'k' && header[6] == 'i' && header[7] == 'p') ||
            (header[4] == 'w' && header[5] == 'i' && header[6] == 'd' && header[7] == 'e')))
        {
            return InspectMp4(stream, header, fileName);
        }

        // 3. Check FLAC ('fLaC': 0x66 0x4C 0x61 0x43)
        if (header[0] == 'f' && header[1] == 'L' && header[2] == 'a' && header[3] == 'C')
        {
            return InspectFlac(header);
        }

        // 4. Check AVI (RIFF....AVI )
        if (bytesRead >= 12 && header[0] == 'R' && header[1] == 'I' && header[2] == 'F' && header[3] == 'F' &&
            header[8] == 'A' && header[9] == 'V' && header[10] == 'I' && header[11] == ' ')
        {
            return InspectAvi(header, fileName);
        }

        // 5. Check WAV (RIFF....WAVE)
        if (bytesRead >= 12 && header[0] == 'R' && header[1] == 'I' && header[2] == 'F' && header[3] == 'F' &&
            header[8] == 'W' && header[9] == 'A' && header[10] == 'V' && header[11] == 'E')
        {
            return InspectWav(header, fileName);
        }

        // 6. Check ID3v2-tagged audio (MP3, FLAC, WAV, AAC, etc.)
        if (header[0] == 'I' && header[1] == 'D' && header[2] == '3')
        {
            return InspectId3Tagged(header, bytesRead, fileName);
        }

        // 7. Check MP3 Frame Sync (0xFF 0xFB/0xFA/etc.)
        if (header[0] == 0xFF && (header[1] & 0xE0) == 0xE0)
        {
            return InspectMp3(header, fileName);
        }

        // Fallback: heuristic name inspector
        // 8. Check ISO 9660 / UDF disc image
        if (IsIsoOrUdf(header, bytesRead))
        {
            return InspectIso(fileName);
        }

        return InspectByFileName(fileName);
    }

    private record struct EbmlParserContext
    {
        public ulong TimecodeScale { get; set; }
        public double DurationRaw { get; set; }
        public bool IsCurrentAudioTrackAccepted { get; set; }
        public int CurrentTrackChannels { get; set; }
        public int CurrentTrackSampleRate { get; set; }
        public int CurrentTrackOutputSampleRate { get; set; }
        public int CurrentTrackBitDepth { get; set; }
        public string CurrentTrackName { get; set; }
        public bool HasHdr10Plus { get; set; }
        public bool HasDolbyVision { get; set; }
        public long SegmentDataStart { get; set; }
        public long TracksSeekPosition { get; set; }
    }

    private static MediaContainerInfo InspectMatroska(byte[] header, string fileName)
    {
        return InspectMatroska(null, header, fileName);
    }

    private static MediaContainerInfo InspectMatroska(Stream stream, byte[] header, string fileName)
    {
        var info = new MediaContainerInfo
        {
            ContainerFormat = "Matroska (MKV)",
        };

        var context = new EbmlParserContext
        {
            TimecodeScale = 1000000UL,
        };

        try
        {
            var offset = 0;
            ParseEbmlContainer(header, ref offset, header.Length, info, ref context);

            if (stream != null && stream.CanSeek && context.TracksSeekPosition > 0 && string.IsNullOrEmpty(info.VideoCodec))
            {
                var tracksOffset = context.SegmentDataStart + context.TracksSeekPosition;
                if (tracksOffset > 0 && tracksOffset < stream.Length)
                {
                    var originalPos = stream.Position;
                    try
                    {
                        stream.Seek(tracksOffset, SeekOrigin.Begin);
                        var tracksBuffer = new byte[65536];
                        var read = stream.Read(tracksBuffer, 0, tracksBuffer.Length);
                        if (read > 0)
                        {
                            var tOffset = 0;
                            ParseEbmlContainer(tracksBuffer, ref tOffset, read, info, ref context);
                        }
                    }
                    catch (Exception ex)
                    {
                        StaticLogger.Trace(ex, "EBML tracks element seek or parse error");
                    }
                    finally
                    {
                        stream.Seek(originalPos, SeekOrigin.Begin);
                    }
                }
            }

            FinalizeMatroskaInfo(header, info, ref context, fileName);
        }
        catch (Exception ex)
        {
            StaticLogger.Debug(ex, "Failed to parse EBML container for {0}; falling back to filename inspection", fileName);
            return InspectByFileName(fileName);
        }

        return info;
    }

    private static void ParseEbmlContainer(byte[] header, ref int offset, int limit, MediaContainerInfo info, ref EbmlParserContext context)
    {
        while (offset < limit)
        {
            if (!ReadElementId(header, ref offset, out var id, out _))
            {
                break;
            }

            if (!ReadElementSize(header, ref offset, out var size, out _))
            {
                break;
            }

            var elemSize = size < 0 ? limit - offset : (int)Math.Min((long)offset + size, limit) - offset;
            var childLimit = size < 0 ? limit : offset + elemSize;

            switch (id)
            {
                case 0x1A45DFA3: // EBML Header
                case 0x1549A966: // Info
                case 0x1654AE6B: // Tracks
                    // Descend into container without advancing past its children
                    break;

                case 0x18538067: // Segment
                    context.SegmentDataStart = offset;
                    break;

                case 0x114D9B74: // SeekHead
                    ParseEbmlSeekHead(header, offset, elemSize, ref context);
                    offset += elemSize;
                    break;

                case 0x4282: // DocType
                    ParseEbmlDocType(header, offset, elemSize, info);
                    offset += elemSize;
                    break;

                case 0x2AD7B1: // TimestampScale / TimecodeScale
                    ParseEbmlTimestampScale(header, offset, elemSize, info, ref context);
                    offset += elemSize;
                    break;

                case 0x4489: // Duration
                    ParseEbmlDuration(header, offset, elemSize, info, ref context);
                    offset += elemSize;
                    break;

                case 0xAE: // TrackEntry
                    ParseEbmlTrackEntry(header, ref offset, childLimit, info, ref context);
                    break;

                case 0xE0: // VideoSettings
                    ParseEbmlVideoTrack(header, ref offset, childLimit, info, ref context);
                    break;

                case 0xE1: // AudioSettings
                    ParseEbmlAudioTrack(header, ref offset, childLimit, info, ref context);
                    break;

                case 0x55B0: // Colour
                    ParseEbmlColourElement(header, ref offset, childLimit, info);
                    break;

                case 0x41E4: // BlockAdditionMapping
                    ParseEbmlBlockAdditionMapping(header, offset, elemSize, ref context);
                    offset += elemSize;
                    break;

                case 0x86: // CodecID
                    ParseEbmlCodecId(header, offset, elemSize, info, ref context);
                    offset += elemSize;
                    break;

                case 0x536E: // Name (Track Name)
                    var trackName = ReadEbmlString(header, offset, elemSize);
                    context.CurrentTrackName = trackName;
                    if (context.IsCurrentAudioTrackAccepted &&
                        !string.IsNullOrEmpty(info.AudioCodec))
                    {
                        if (info.AudioCodec.Contains("E-AC3", StringComparison.OrdinalIgnoreCase) ||
                            info.AudioCodec.Contains("DD+", StringComparison.OrdinalIgnoreCase) ||
                            info.AudioCodec.Contains("Dolby Digital Plus", StringComparison.OrdinalIgnoreCase))
                        {
                            if (Regex.IsMatch(trackName, @"\b(ATMOS|JOC)\b", RegexOptions.IgnoreCase, TimeSpan.FromSeconds(2)))
                            {
                                ApplyAudioCodec(info, "Dolby Atmos", null, 48);
                            }
                        }
                        else if (info.AudioCodec.Equals("Dolby TrueHD", StringComparison.OrdinalIgnoreCase))
                        {
                            if (Regex.IsMatch(trackName, @"\bATMOS\b", RegexOptions.IgnoreCase, TimeSpan.FromSeconds(2)))
                            {
                                info.AudioCodec = "Dolby TrueHD / Atmos";
                            }
                        }
                    }

                    offset += elemSize;
                    break;

                case 0x63A2: // CodecPrivate
                    ParseEbmlCodecPrivate(header, offset, elemSize, ref context);
                    offset += elemSize;
                    break;

                case 0xB0: // PixelWidth
                case 0xBA: // PixelHeight
                    ParseEbmlVideoDimension(header, offset, elemSize, id, info);
                    offset += elemSize;
                    break;

                case 0x9F: // Channels
                case 0xB5: // SamplingFrequency
                case 0x78B5: // OutputSamplingFrequency
                case 0x6264: // BitDepth
                    ParseEbmlAudioField(header, offset, elemSize, id, info, ref context);
                    offset += elemSize;
                    break;

                case 0x55B7: // TransferCharacteristics
                case 0x55B8: // Primaries
                    ParseEbmlColourField(header, offset, elemSize, id, info);
                    offset += elemSize;
                    break;

                case 0x1F43B675: // Cluster
                case 0x1C53BB6B: // Cues
                case 0x1941A469: // Attachments
                case 0x1254C367: // Tags
                case 0x1043A770: // Chapters
                default:
                    offset += elemSize;
                    break;
            }
        }
    }

    private static void ParseEbmlTrackEntry(byte[] header, ref int offset, int trackEnd, MediaContainerInfo info, ref EbmlParserContext context)
    {
        context.IsCurrentAudioTrackAccepted = false;
        context.CurrentTrackChannels = 0;
        context.CurrentTrackSampleRate = 0;
        context.CurrentTrackOutputSampleRate = 0;
        context.CurrentTrackBitDepth = 0;
        context.CurrentTrackName = null;

        var trackType = 0;
        string trackCodecId = null;
        string trackName = null;
        string trackLanguage = null;
        string trackLanguageIetf = null;

        while (offset < trackEnd)
        {
            var elemStart = offset;
            if (!ReadElementId(header, ref offset, out var id, out _))
            {
                break;
            }

            if (id == 0xAE || id == 0x1654AE6B || id == 0x1F43B675 || id == 0x1254C367 || id == 0x1043A770 || id == 0x1C53BB6B || id == 0x1941A469)
            {
                offset = elemStart;
                break;
            }

            if (!ReadElementSize(header, ref offset, out var size, out _))
            {
                break;
            }

            var elemSize = size < 0 ? trackEnd - offset : (int)Math.Min((long)offset + size, trackEnd) - offset;
            var childLimit = size < 0 ? trackEnd : offset + elemSize;

            switch (id)
            {
                case 0x83: // TrackType
                    var rawType = ReadEbmlUInt(header, offset, elemSize);
                    trackType = rawType > int.MaxValue ? int.MaxValue : (int)rawType;
                    offset += elemSize;
                    break;

                case 0x22B59C: // Language
                    trackLanguage = ReadEbmlString(header, offset, elemSize);
                    offset += elemSize;
                    break;

                case 0x22B59D: // LanguageIETF
                    trackLanguageIetf = ReadEbmlString(header, offset, elemSize);
                    offset += elemSize;
                    break;

                case 0x536E: // Name (Track Name)
                    trackName = ReadEbmlString(header, offset, elemSize);
                    context.CurrentTrackName = trackName;
                    offset += elemSize;
                    break;

                case 0x86: // CodecID
                    trackCodecId = ReadEbmlString(header, offset, elemSize);
                    offset += elemSize;
                    break;

                case 0x63A2: // CodecPrivate
                    ParseEbmlCodecPrivate(header, offset, elemSize, ref context);
                    offset += elemSize;
                    break;

                case 0x41E4: // BlockAdditionMapping
                    ParseEbmlBlockAdditionMapping(header, offset, elemSize, ref context);
                    offset += elemSize;
                    break;

                case 0xE0: // VideoSettings
                    ParseEbmlVideoTrack(header, ref offset, childLimit, info, ref context);
                    break;

                case 0xE1: // AudioSettings
                    ParseEbmlAudioTrack(header, ref offset, childLimit, info, ref context);
                    break;

                case 0x55B0: // Colour
                    ParseEbmlColourElement(header, ref offset, childLimit, info);
                    break;

                case 0xB0: // PixelWidth
                case 0xBA: // PixelHeight
                    ParseEbmlVideoDimension(header, offset, elemSize, id, info);
                    offset += elemSize;
                    break;

                case 0x9F: // Channels
                case 0xB5: // SamplingFrequency
                case 0x78B5: // OutputSamplingFrequency
                case 0x6264: // BitDepth
                    ParseEbmlAudioField(header, offset, elemSize, id, info, ref context);
                    offset += elemSize;
                    break;

                case 0x55B7: // TransferCharacteristics
                case 0x55B8: // Primaries
                    ParseEbmlColourField(header, offset, elemSize, id, info);
                    offset += elemSize;
                    break;

                default:
                    offset += elemSize;
                    break;
            }
        }

        if (trackType == 17 || (trackType == 0 && trackCodecId != null && trackCodecId.StartsWith("S_", StringComparison.OrdinalIgnoreCase)))
        {
            AddParsedSubtitleTrack(info, trackLanguage, trackLanguageIetf, trackName, trackCodecId);
        }
        else if (trackType == 2 || (trackType == 0 && trackCodecId != null && trackCodecId.StartsWith("A_", StringComparison.OrdinalIgnoreCase)))
        {
            if (!string.IsNullOrEmpty(trackCodecId))
            {
                ApplyEbmlAudioTrack(info, trackCodecId, trackName, context.CurrentTrackChannels, ref context);
                if (context.IsCurrentAudioTrackAccepted)
                {
                    var sampleRate = context.CurrentTrackOutputSampleRate > 0
                        ? context.CurrentTrackOutputSampleRate
                        : context.CurrentTrackSampleRate;
                    if (sampleRate > 0)
                    {
                        info.AudioSampleRate = sampleRate;
                    }

                    if (context.CurrentTrackBitDepth > 0)
                    {
                        info.AudioBitDepth = context.CurrentTrackBitDepth;
                    }
                }
            }
        }
        else if (trackType == 1 || (trackType == 0 && trackCodecId != null && trackCodecId.StartsWith("V_", StringComparison.OrdinalIgnoreCase)))
        {
            if (string.IsNullOrEmpty(info.VideoCodec) && !string.IsNullOrEmpty(trackCodecId))
            {
                ApplyVideoCodecId(info, trackCodecId);
            }

            if (!string.IsNullOrEmpty(trackName) && Regex.IsMatch(trackName, @"\b(DV|DOVI)\b|\bDOLBY\s*VISION\b", RegexOptions.IgnoreCase, TimeSpan.FromSeconds(2)))
            {
                context.HasDolbyVision = true;
            }
        }
    }

    private static void ParseEbmlVideoTrack(byte[] header, ref int offset, int videoEnd, MediaContainerInfo info, ref EbmlParserContext context)
    {
        while (offset < videoEnd)
        {
            var elemStart = offset;
            if (!ReadElementId(header, ref offset, out var id, out _))
            {
                break;
            }

            if (id == 0xAE || id == 0xE1 || id == 0x1654AE6B || id == 0x1F43B675)
            {
                offset = elemStart;
                break;
            }

            if (!ReadElementSize(header, ref offset, out var size, out _))
            {
                break;
            }

            var elemSize = size < 0 ? videoEnd - offset : (int)Math.Min((long)offset + size, videoEnd) - offset;
            var childLimit = size < 0 ? videoEnd : offset + elemSize;

            switch (id)
            {
                case 0xB0: // PixelWidth
                case 0xBA: // PixelHeight
                    ParseEbmlVideoDimension(header, offset, elemSize, id, info);
                    offset += elemSize;
                    break;

                case 0x55B0: // Colour
                    ParseEbmlColourElement(header, ref offset, childLimit, info);
                    break;

                case 0x55B7: // TransferCharacteristics
                case 0x55B8: // Primaries
                    ParseEbmlColourField(header, offset, elemSize, id, info);
                    offset += elemSize;
                    break;

                default:
                    offset += elemSize;
                    break;
            }
        }
    }

    private static void ParseEbmlAudioTrack(byte[] header, ref int offset, int audioEnd, MediaContainerInfo info, ref EbmlParserContext context)
    {
        while (offset < audioEnd)
        {
            var elemStart = offset;
            if (!ReadElementId(header, ref offset, out var id, out _))
            {
                break;
            }

            if (id == 0xAE || id == 0xE0 || id == 0x1654AE6B || id == 0x1F43B675)
            {
                offset = elemStart;
                break;
            }

            if (!ReadElementSize(header, ref offset, out var size, out _))
            {
                break;
            }

            var elemSize = size < 0 ? audioEnd - offset : (int)Math.Min((long)offset + size, audioEnd) - offset;

            switch (id)
            {
                case 0x9F: // Channels
                case 0xB5: // SamplingFrequency
                case 0x78B5: // OutputSamplingFrequency
                case 0x6264: // BitDepth
                    ParseEbmlAudioField(header, offset, elemSize, id, info, ref context);
                    break;

                default:
                    break;
            }

            offset += elemSize;
        }
    }

    private static void ParseEbmlColourElement(byte[] header, ref int offset, int colourEnd, MediaContainerInfo info)
    {
        while (offset < colourEnd)
        {
            var elemStart = offset;
            if (!ReadElementId(header, ref offset, out var id, out _))
            {
                break;
            }

            if (id == 0xAE || id == 0xE0 || id == 0xE1 || id == 0x1654AE6B || id == 0xB0 || id == 0xBA || id == 0x9F)
            {
                offset = elemStart;
                break;
            }

            if (!ReadElementSize(header, ref offset, out var size, out _))
            {
                break;
            }

            var elemSize = size < 0 ? colourEnd - offset : (int)Math.Min((long)offset + size, colourEnd) - offset;

            switch (id)
            {
                case 0x55B7: // TransferCharacteristics
                case 0x55B8: // Primaries
                    ParseEbmlColourField(header, offset, elemSize, id, info);
                    break;

                default:
                    break;
            }

            offset += elemSize;
        }
    }

    private static void ParseEbmlDocType(byte[] data, int offset, int length, MediaContainerInfo info)
    {
        var docType = ReadEbmlString(data, offset, length);
        if (docType.Equals("webm", StringComparison.OrdinalIgnoreCase))
        {
            info.ContainerFormat = "WebM";
        }
        else if (docType.Equals("matroska", StringComparison.OrdinalIgnoreCase))
        {
            info.ContainerFormat = "Matroska (MKV)";
        }
    }

    private static void ParseEbmlTimestampScale(byte[] data, int offset, int length, MediaContainerInfo info, ref EbmlParserContext context)
    {
        var ts = ReadEbmlUInt(data, offset, length);
        if (ts > 0)
        {
            context.TimecodeScale = ts;
            if (context.DurationRaw > 0)
            {
                info.DurationSeconds = (context.DurationRaw * context.TimecodeScale) / 1000000000.0;
            }
        }
    }

    private static void ParseEbmlDuration(byte[] data, int offset, int length, MediaContainerInfo info, ref EbmlParserContext context)
    {
        var dur = ReadEbmlFloat(data, offset, length);
        if (dur > 0)
        {
            context.DurationRaw = dur;
            info.DurationSeconds = (context.DurationRaw * context.TimecodeScale) / 1000000000.0;
        }
    }

    private static void ParseEbmlCodecId(byte[] data, int offset, int length, MediaContainerInfo info, ref EbmlParserContext context)
    {
        var codecId = ReadEbmlString(data, offset, length);
        context.IsCurrentAudioTrackAccepted = ApplyCodecId(info, codecId, context.CurrentTrackName);
        if (context.IsCurrentAudioTrackAccepted)
        {
            if (context.CurrentTrackChannels > 0)
            {
                info.AudioChannels = FormatAudioChannels(context.CurrentTrackChannels);
            }

            var sampleRate = context.CurrentTrackOutputSampleRate > 0
                ? context.CurrentTrackOutputSampleRate
                : context.CurrentTrackSampleRate;
            if (sampleRate > 0)
            {
                info.AudioSampleRate = sampleRate;
            }

            if (context.CurrentTrackBitDepth > 0)
            {
                info.AudioBitDepth = context.CurrentTrackBitDepth;
            }
        }
    }

    private static void ParseEbmlCodecPrivate(byte[] data, int offset, int length, ref EbmlParserContext context)
    {
        if (ParseHvcCForHdr10Plus(data, offset, length) || ScanBufferForHdr10PlusSei(data, offset, length))
        {
            context.HasHdr10Plus = true;
        }

        if (ScanBufferForDolbyVision(data, offset, length))
        {
            context.HasDolbyVision = true;
        }
    }

    private static void ParseEbmlVideoDimension(byte[] header, int offset, int elemSize, uint id, MediaContainerInfo info)
    {
        // 0xB0: PixelWidth
        if (id == 0xB0)
        {
            var rawWidth = ReadEbmlUInt(header, offset, elemSize);
            var width = rawWidth > int.MaxValue ? int.MaxValue : (int)rawWidth;
            if (info.Width == 0 && width > 0)
            {
                info.Width = width;
            }
        }

        // 0xBA: PixelHeight
        else if (id == 0xBA)
        {
            var rawHeight = ReadEbmlUInt(header, offset, elemSize);
            var height = rawHeight > int.MaxValue ? int.MaxValue : (int)rawHeight;
            if (info.Height == 0 && height > 0)
            {
                info.Height = height;
            }
        }
    }

    private static void ParseEbmlAudioField(byte[] header, int offset, int elemSize, uint id, MediaContainerInfo info, ref EbmlParserContext context)
    {
        switch (id)
        {
            case 0x9F: // Channels
                var rawChannels = ReadEbmlUInt(header, offset, elemSize);
                var channels = rawChannels > int.MaxValue ? int.MaxValue : (int)rawChannels;
                context.CurrentTrackChannels = channels;
                if (channels > 0 && context.IsCurrentAudioTrackAccepted)
                {
                    info.AudioChannels = FormatAudioChannels(channels);
                }

                break;

            case 0xB5: // SamplingFrequency
                var sampleRate = ReadEbmlFloat(header, offset, elemSize);
                if (sampleRate > 0)
                {
                    var rate = (int)sampleRate;
                    context.CurrentTrackSampleRate = rate;
                    if (context.IsCurrentAudioTrackAccepted)
                    {
                        info.AudioSampleRate = rate;
                    }
                }

                break;

            case 0x78B5: // OutputSamplingFrequency
                var outputSampleRate = ReadEbmlFloat(header, offset, elemSize);
                if (outputSampleRate > 0)
                {
                    var outputRate = (int)outputSampleRate;
                    context.CurrentTrackOutputSampleRate = outputRate;
                    if (context.IsCurrentAudioTrackAccepted)
                    {
                        info.AudioSampleRate = outputRate;
                    }
                }

                break;

            case 0x6264: // BitDepth
                var rawBitDepth = ReadEbmlUInt(header, offset, elemSize);
                var bitDepth = rawBitDepth > int.MaxValue ? int.MaxValue : (int)rawBitDepth;
                if (bitDepth > 0)
                {
                    context.CurrentTrackBitDepth = bitDepth;
                    if (context.IsCurrentAudioTrackAccepted)
                    {
                        info.AudioBitDepth = bitDepth;
                    }
                }

                break;

            default:
                // Other values carry no information we extract.
                break;
        }
    }

    private static void ParseEbmlColourField(byte[] header, int offset, int elemSize, uint id, MediaContainerInfo info)
    {
        // 0x55B7: TransferCharacteristics
        if (id == 0x55B7)
        {
            var tc = ReadEbmlUInt(header, offset, elemSize);
            if (tc == 16)
            {
                info.HdrFormat = (info.HdrFormat == "Dolby Vision" || info.HdrFormat?.StartsWith("Dolby Vision") == true) ? "Dolby Vision / HDR10" : "HDR10";
            }
            else if (tc == 18)
            {
                info.HdrFormat = (info.HdrFormat == "Dolby Vision" || info.HdrFormat?.StartsWith("Dolby Vision") == true) ? "Dolby Vision / HLG" : "HLG";
            }
        }

        // 0x55B8: Primaries
        else if (id == 0x55B8)
        {
            var primaries = ReadEbmlUInt(header, offset, elemSize);
            if (primaries == 9)
            {
                if (info.HdrFormat == "Dolby Vision" || info.HdrFormat?.StartsWith("Dolby Vision") == true)
                {
                    info.HdrFormat = "Dolby Vision / HDR10";
                }
                else if (string.IsNullOrEmpty(info.HdrFormat) || info.HdrFormat == "SDR")
                {
                    info.HdrFormat = "HDR10";
                }
            }
        }
    }

    internal static string FormatAudioChannels(int channels)
    {
        if (channels <= 0)
        {
            return null;
        }

        return channels switch
        {
            1 => "1.0",
            2 => "2.0",
            3 => "2.1",
            4 => "4.0",
            5 => "5.0",
            6 => "5.1",
            7 => "6.1",
            8 => "7.1",
            _ => $"{channels}.0",
        };
    }

    private static int GetAc3ChannelCountFromAcmodLfeon(int acmod, int lfeon)
    {
        if (acmod < 0 || acmod > 7)
        {
            return 0;
        }

        ReadOnlySpan<byte> ac3Channels = stackalloc byte[] { 2, 1, 2, 3, 3, 4, 4, 5 };
        return ac3Channels[acmod] + (lfeon != 0 ? 1 : 0);
    }

    private ref struct Mp4BitReader
    {
        private readonly byte[] data;
        private readonly int end;
        private int bytePos;
        private int bitPos;

        public Mp4BitReader(byte[] data, int offset, int length)
        {
            this.data = data;
            this.bytePos = offset;
            this.end = offset + length;
            this.bitPos = 0;
        }

        public int Read(int count)
        {
            var result = 0;
            for (var i = 0; i < count; i++)
            {
                if (this.bytePos >= this.end)
                {
                    return result;
                }

                var bit = (this.data[this.bytePos] >> (7 - this.bitPos)) & 1;
                result = (result << 1) | bit;
                this.bitPos++;
                if (this.bitPos == 8)
                {
                    this.bitPos = 0;
                    this.bytePos++;
                }
            }

            return result;
        }
    }

    private static bool TryParseDac3Payload(byte[] data, int offset, int length, out int channelCount)
    {
        channelCount = 0;
        if (length < 2)
        {
            return false;
        }

        var reader = new Mp4BitReader(data, offset, length);
        _ = reader.Read(2);
        _ = reader.Read(5);
        _ = reader.Read(3);
        var acmod = reader.Read(3);
        var lfeon = reader.Read(1);
        channelCount = GetAc3ChannelCountFromAcmodLfeon(acmod, lfeon);
        return channelCount > 0;
    }

    private static bool TryParseDec3Payload(byte[] data, int offset, int length, out int channelCount)
    {
        channelCount = 0;
        if (length < 2)
        {
            return false;
        }

        var reader = new Mp4BitReader(data, offset, length);
        _ = reader.Read(13);
        var numIndSub = reader.Read(3);
        _ = reader.Read(4);

        for (var i = 0; i <= numIndSub; i++)
        {
            if (i > 0)
            {
                _ = reader.Read(9);
            }

            _ = reader.Read(2);
            _ = reader.Read(5);
            _ = reader.Read(3);
            var acmod = reader.Read(3);
            var lfeon = reader.Read(1);
            channelCount = GetAc3ChannelCountFromAcmodLfeon(acmod, lfeon);
            if (channelCount > 0)
            {
                return true;
            }
        }

        return false;
    }

    private static bool TryGetMp4Ac3ChannelCount(byte[] data, int childOffset, int childLimit, out int channelCount)
    {
        channelCount = 0;
        while (childOffset + 8 <= childLimit && childOffset + 8 <= data.Length)
        {
            var cSize = ((uint)data[childOffset] << 24) | ((uint)data[childOffset + 1] << 16) | ((uint)data[childOffset + 2] << 8) | data[childOffset + 3];
            if (cSize < 8 || childOffset + cSize > childLimit)
            {
                break;
            }

            var cType = Encoding.ASCII.GetString(data, childOffset + 4, 4);
            var payloadOffset = childOffset + 8;
            var payloadLength = (int)cSize - 8;
            if (cType == "dac3" && TryParseDac3Payload(data, payloadOffset, payloadLength, out channelCount))
            {
                return true;
            }

            if (cType == "dec3" && TryParseDec3Payload(data, payloadOffset, payloadLength, out channelCount))
            {
                return true;
            }

            childOffset += (int)cSize;
        }

        return false;
    }

    private static void FinalizeMatroskaInfo(byte[] header, MediaContainerInfo info, ref EbmlParserContext context, string fileName)
    {
        FinalizeHdrFormat(header, info, ref context);

        if (info.Width > 0 && string.IsNullOrEmpty(info.Resolution))
        {
            ApplyResolution(info, info.Width, info.Height);
        }

        var span = header.AsSpan();
        ScanFallbackVideoCodecs(span, info);
        ScanFallbackAudioCodecs(span, info);
        ScanFallbackSubtitles(span, info);

        if (!string.IsNullOrEmpty(info.AudioCodec) &&
            (info.AudioCodec.Contains("E-AC3", StringComparison.OrdinalIgnoreCase) ||
            info.AudioCodec.Contains("DD+", StringComparison.OrdinalIgnoreCase) ||
            info.AudioCodec.Contains("Dolby Digital Plus", StringComparison.OrdinalIgnoreCase)))
        {
            var headerText = Encoding.UTF8.GetString(header);
            if (Regex.IsMatch(headerText, @"\b(ATMOS|JOC)\b", RegexOptions.IgnoreCase, TimeSpan.FromSeconds(2)))
            {
                ApplyAudioCodec(info, "Dolby Atmos", null, 48);
            }
        }
        else if (!string.IsNullOrEmpty(info.AudioCodec) &&
                string.Equals(info.AudioCodec, "Dolby TrueHD", StringComparison.OrdinalIgnoreCase))
        {
            var headerText = Encoding.UTF8.GetString(header);
            if (Regex.IsMatch(headerText, @"\bATMOS\b", RegexOptions.IgnoreCase, TimeSpan.FromSeconds(2)) ||
                (!string.IsNullOrEmpty(fileName) && Regex.IsMatch(fileName, @"\bATMOS\b", RegexOptions.IgnoreCase, TimeSpan.FromSeconds(2))))
            {
                info.AudioCodec = "Dolby TrueHD / Atmos";
            }
        }

        ApplyFilenameHints(info, fileName);
    }

    private static void ParseEbmlBlockAdditionMapping(byte[] header, int offset, int mappingSize, ref EbmlParserContext context)
    {
        if (ScanBufferForDolbyVision(header, offset, mappingSize))
        {
            context.HasDolbyVision = true;
            return;
        }

        var curr = offset;
        var end = offset + mappingSize;

        while (curr < end)
        {
            if (!ReadElementId(header, ref curr, out var id, out _))
            {
                break;
            }

            if (!ReadElementSize(header, ref curr, out var size, out _))
            {
                break;
            }

            var elemSize = size < 0 ? end - curr : (int)Math.Min((long)curr + size, end) - curr;

            switch (id)
            {
                case 0x41E7: // BlockAddIDType (4 = Dolby Vision)
                    var addIdType = ReadEbmlUInt(header, curr, elemSize);
                    if (addIdType == 4)
                    {
                        context.HasDolbyVision = true;
                    }

                    break;

                case 0x41E8: // BlockAddIDName
                    var name = ReadEbmlString(header, curr, elemSize);
                    if (name != null && name.Contains("Dolby Vision", StringComparison.OrdinalIgnoreCase))
                    {
                        context.HasDolbyVision = true;
                    }

                    break;

                case 0x41ED: // BlockAddIDExtraData
                    if (ScanBufferForDolbyVision(header, curr, elemSize))
                    {
                        context.HasDolbyVision = true;
                    }

                    break;

                default:
                    break;
            }

            curr += elemSize;
        }
    }

    private static bool ScanBufferForDolbyVision(byte[] data, int offset, int length)
    {
        if (data == null || length < 2 || offset < 0 || offset + length > data.Length)
        {
            return false;
        }

        ReadOnlySpan<byte> span = data.AsSpan(offset, length);

        // 1. Check for Dolby Vision box FourCC: dvcC, dvvC, dvwC
        if (span.IndexOf("dvcC"u8) >= 0 || span.IndexOf("dvvC"u8) >= 0 || span.IndexOf("dvwC"u8) >= 0)
        {
            return true;
        }

        // 2. Check for raw or start-coded HEVC Dolby Vision RPU NAL unit (type 62 = 0x7C 0x01)
        if (span[0] == 0x7C && span[1] == 0x01)
        {
            return true;
        }

        for (var i = 0; i + 4 < span.Length; i++)
        {
            if (span[i] == 0x00 && span[i + 1] == 0x00)
            {
                if (span[i + 2] == 0x01 && span[i + 3] == 0x7C && span[i + 4] == 0x01)
                {
                    return true;
                }

                if (i + 5 < span.Length && span[i + 2] == 0x00 && span[i + 3] == 0x01 && span[i + 4] == 0x7C && span[i + 5] == 0x01)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static void FinalizeHdrFormat(byte[] header, MediaContainerInfo info, ref EbmlParserContext context)
    {
        if (!context.HasHdr10Plus && ScanBufferForHdr10PlusSei(header, 0, header.Length))
        {
            context.HasHdr10Plus = true;
        }

        if (!context.HasDolbyVision && ScanBufferForDolbyVision(header, 0, header.Length))
        {
            context.HasDolbyVision = true;
        }

        if (context.HasDolbyVision)
        {
            if (context.HasHdr10Plus || info.HdrFormat == "HDR10+")
            {
                info.HdrFormat = "Dolby Vision / HDR10+";
            }
            else if (info.HdrFormat == "HDR10")
            {
                info.HdrFormat = "Dolby Vision / HDR10";
            }
            else if (info.HdrFormat == "HLG")
            {
                info.HdrFormat = "Dolby Vision / HLG";
            }
            else if (string.IsNullOrEmpty(info.HdrFormat) || info.HdrFormat == "SDR")
            {
                info.HdrFormat = "Dolby Vision";
            }
        }
        else if (context.HasHdr10Plus)
        {
            if (info.HdrFormat == "Dolby Vision" || info.HdrFormat == "Dolby Vision / HDR10")
            {
                info.HdrFormat = "Dolby Vision / HDR10+";
            }
            else
            {
                info.HdrFormat = "HDR10+";
            }
        }
    }

    private static void ScanFallbackVideoCodecs(ReadOnlySpan<byte> span, MediaContainerInfo info)
    {
        if (info.VideoCodec != null)
        {
            return;
        }

        if (span.IndexOf("V_MPEGH/ISO/HEVC"u8) >= 0)
        {
            info.VideoCodec = "HEVC (H.265)";
        }
        else if (span.IndexOf("V_AV1"u8) >= 0)
        {
            info.VideoCodec = "AV1";
        }
        else if (span.IndexOf("V_VP9"u8) >= 0)
        {
            info.VideoCodec = "VP9";
        }
        else if (span.IndexOf("V_VP8"u8) >= 0)
        {
            info.VideoCodec = "VP8";
        }
        else if (span.IndexOf("V_MPEG4/ISO/AVC"u8) >= 0)
        {
            info.VideoCodec = "H.264";
        }
    }

    private static void ScanFallbackAudioCodecs(ReadOnlySpan<byte> span, MediaContainerInfo info)
    {
        if (info.AudioCodec != null)
        {
            return;
        }

        if (span.IndexOf("A_TRUEHD"u8) >= 0)
        {
            var headerText = Encoding.UTF8.GetString(span);
            var isAtmos = Regex.IsMatch(headerText, @"\bATMOS\b", RegexOptions.IgnoreCase, TimeSpan.FromSeconds(2));
            ApplyAudioCodec(info, isAtmos ? "Dolby TrueHD / Atmos" : "Dolby TrueHD", null, 50);
        }
        else if (span.IndexOf("A_EAC3/JOC"u8) >= 0 || span.IndexOf("A_EAC3-JOC"u8) >= 0)
        {
            ApplyAudioCodec(info, "Dolby Atmos", null, 48);
        }
        else if (span.IndexOf("A_DTS/HD"u8) >= 0 || span.IndexOf("A_DTS-HD"u8) >= 0 || span.IndexOf("A_DTS/LOSSLESS"u8) >= 0)
        {
            ApplyAudioCodec(info, "DTS-HD MA", null, 45);
        }
        else if (span.IndexOf("A_EAC3"u8) >= 0)
        {
            var headerText = Encoding.UTF8.GetString(span);
            if (Regex.IsMatch(headerText, @"\b(ATMOS|JOC)\b", RegexOptions.IgnoreCase, TimeSpan.FromSeconds(2)))
            {
                ApplyAudioCodec(info, "Dolby Atmos", null, 48);
            }
            else
            {
                ApplyAudioCodec(info, "E-AC3 / Dolby Digital Plus", null, 25);
            }
        }
        else if (span.IndexOf("A_AC3"u8) >= 0)
        {
            ApplyAudioCodec(info, "AC3 / Dolby Digital", null, 15);
        }
        else if (span.IndexOf("A_DTS"u8) >= 0)
        {
            ApplyAudioCodec(info, "DTS", null, 20);
        }
        else if (span.IndexOf("A_FLAC"u8) >= 0)
        {
            ApplyAudioCodec(info, "FLAC", null, 35);
        }
        else if (span.IndexOf("A_OPUS"u8) >= 0)
        {
            ApplyAudioCodec(info, "Opus", null, 12);
        }
        else if (span.IndexOf("A_AAC"u8) >= 0)
        {
            ApplyAudioCodec(info, "AAC", null, 10);
        }
    }

    private static void ScanFallbackSubtitles(ReadOnlySpan<byte> span, MediaContainerInfo info)
    {
        if (info.SubtitleTracks.Count > 0)
        {
            return;
        }

        if (span.IndexOf("S_TEXT/UTF8"u8) >= 0 || span.IndexOf("S_TEXT/ASCII"u8) >= 0)
        {
            AddSubtitleTrack(info, "SubRip (SRT)");
        }

        if (span.IndexOf("S_TEXT/ASS"u8) >= 0)
        {
            AddSubtitleTrack(info, "Advanced SubStation Alpha");
        }

        if (span.IndexOf("S_TEXT/SSA"u8) >= 0)
        {
            AddSubtitleTrack(info, "SubStation Alpha");
        }

        if (span.IndexOf("S_VOBSUB"u8) >= 0)
        {
            AddSubtitleTrack(info, "VobSub");
        }

        if (span.IndexOf("S_HDMV/PGS"u8) >= 0)
        {
            AddSubtitleTrack(info, "PGS Subtitles");
        }

        if (span.IndexOf("S_DVBSUB"u8) >= 0)
        {
            AddSubtitleTrack(info, "DVB Subtitles");
        }

        if (span.IndexOf("S_TEXT/WEBVTT"u8) >= 0 || span.IndexOf("S_TEXT/VTT"u8) >= 0)
        {
            AddSubtitleTrack(info, "WebVTT");
        }

        if (span.IndexOf("S_TEXT/USF"u8) >= 0)
        {
            AddSubtitleTrack(info, "Universal Subtitle Format");
        }

        if (span.IndexOf("S_KATE"u8) >= 0)
        {
            AddSubtitleTrack(info, "Kate Subtitles");
        }
    }

    private static void ParseEbmlSeekHead(byte[] data, int offset, int length, ref EbmlParserContext context)
    {
        var seekHeadEnd = Math.Min(offset + length, data.Length);
        while (offset < seekHeadEnd)
        {
            if (!ReadElementId(data, ref offset, out var id, out _))
            {
                break;
            }

            if (!ReadElementSize(data, ref offset, out var size, out _))
            {
                break;
            }

            var elemSize = size < 0 ? seekHeadEnd - offset : (int)Math.Min((long)offset + size, seekHeadEnd) - offset;

            if (id == 0x4DBB)
            {
                ParseEbmlSeekEntry(data, offset, elemSize, ref context);
            }

            offset += elemSize;
        }
    }

    private static void ParseEbmlSeekEntry(byte[] data, int offset, int length, ref EbmlParserContext context)
    {
        var seekEnd = Math.Min(offset + length, data.Length);
        uint seekId = 0;
        ulong seekPos = 0;

        while (offset < seekEnd)
        {
            if (!ReadElementId(data, ref offset, out var id, out _))
            {
                break;
            }

            if (!ReadElementSize(data, ref offset, out var size, out _))
            {
                break;
            }

            var elemSize = size < 0 ? seekEnd - offset : (int)Math.Min((long)offset + size, seekEnd) - offset;

            if (id == 0x53AB)
            {
                if (elemSize > 0 && offset + elemSize <= data.Length)
                {
                    seekId = 0;
                    for (var i = 0; i < elemSize && i < 4; i++)
                    {
                        seekId = (seekId << 8) | data[offset + i];
                    }
                }
            }
            else if (id == 0x53AC)
            {
                seekPos = ReadEbmlUInt(data, offset, elemSize);
            }

            offset += elemSize;
        }

        if (seekId == 0x1654AE6B)
        {
            context.TracksSeekPosition = (long)Math.Min(seekPos, (ulong)long.MaxValue);
        }
    }

    private static bool ReadElementId(byte[] data, ref int offset, out uint id, out int idLen)
    {
        id = 0;
        idLen = 0;
        if (offset >= data.Length)
        {
            return false;
        }

        var b = data[offset];
        if ((b & 0x80) != 0)
        {
            idLen = 1;
        }
        else if ((b & 0x40) != 0)
        {
            idLen = 2;
        }
        else if ((b & 0x20) != 0)
        {
            idLen = 3;
        }
        else if ((b & 0x10) != 0)
        {
            idLen = 4;
        }
        else
        {
            return false;
        }

        if (offset + idLen > data.Length)
        {
            return false;
        }

        uint result = 0;
        for (var i = 0; i < idLen; i++)
        {
            result = (result << 8) | data[offset + i];
        }

        id = result;
        offset += idLen;
        return true;
    }

    private static bool ReadElementSize(byte[] data, ref int offset, out long size, out int sizeLen)
    {
        size = 0;
        sizeLen = 0;
        if (offset >= data.Length)
        {
            return false;
        }

        var b = data[offset];
        byte mask;
        if ((b & 0x80) != 0)
        {
            sizeLen = 1;
            mask = 0x7F;
        }
        else if ((b & 0x40) != 0)
        {
            sizeLen = 2;
            mask = 0x3F;
        }
        else if ((b & 0x20) != 0)
        {
            sizeLen = 3;
            mask = 0x1F;
        }
        else if ((b & 0x10) != 0)
        {
            sizeLen = 4;
            mask = 0x0F;
        }
        else if ((b & 0x08) != 0)
        {
            sizeLen = 5;
            mask = 0x07;
        }
        else if ((b & 0x04) != 0)
        {
            sizeLen = 6;
            mask = 0x03;
        }
        else if ((b & 0x02) != 0)
        {
            sizeLen = 7;
            mask = 0x01;
        }
        else if ((b & 0x01) != 0)
        {
            sizeLen = 8;
            mask = 0x00;
        }
        else
        {
            return false;
        }

        if (offset + sizeLen > data.Length)
        {
            return false;
        }

        long result = data[offset] & mask;
        var allOnes = (data[offset] & mask) == mask;

        for (var i = 1; i < sizeLen; i++)
        {
            var nextByte = data[offset + i];
            if (nextByte != 0xFF)
            {
                allOnes = false;
            }

            result = (result << 8) | nextByte;
        }

        offset += sizeLen;

        if (allOnes)
        {
            size = -1;
        }
        else
        {
            size = result;
        }

        return true;
    }

    private static string ReadEbmlString(byte[] data, int offset, int length)
    {
        if (length <= 0 || offset + length > data.Length)
        {
            return string.Empty;
        }

        var end = offset + length;
        while (end > offset && data[end - 1] == 0)
        {
            end--;
        }

        return System.Text.Encoding.UTF8.GetString(data, offset, end - offset);
    }

    internal static ulong ReadEbmlUInt(byte[] data, int offset, int length)
    {
        if (data == null || offset < 0 || offset >= data.Length || length <= 0)
        {
            return 0;
        }

        var clampedLength = Math.Min(length, 8);
        ulong val = 0;
        for (var i = 0; i < clampedLength && (offset + i) < data.Length; i++)
        {
            val = (val << 8) | data[offset + i];
        }

        return val;
    }

    private static double ReadEbmlFloat(byte[] data, int offset, int length)
    {
        if (length == 4 && offset + 4 <= data.Length)
        {
            var bytes = new byte[4];
            Array.Copy(data, offset, bytes, 0, 4);
            if (BitConverter.IsLittleEndian)
            {
                Array.Reverse(bytes);
            }

            return BitConverter.ToSingle(bytes, 0);
        }
        else if (length == 8 && offset + 8 <= data.Length)
        {
            var bytes = new byte[8];
            Array.Copy(data, offset, bytes, 0, 8);
            if (BitConverter.IsLittleEndian)
            {
                Array.Reverse(bytes);
            }

            return BitConverter.ToDouble(bytes, 0);
        }

        return 0.0;
    }

    private static bool ApplyCodecId(MediaContainerInfo info, string codecId, string trackName = null)
    {
        if (string.IsNullOrWhiteSpace(codecId))
        {
            return false;
        }

        // Subtitle Codec Identifiers
        if (codecId.StartsWith("S_TEXT/UTF8", StringComparison.OrdinalIgnoreCase) ||
            codecId.StartsWith("S_TEXT/ASCII", StringComparison.OrdinalIgnoreCase))
        {
            AddSubtitleTrack(info, "SubRip (SRT)");
            return false;
        }
        else if (codecId.StartsWith("S_TEXT/ASS", StringComparison.OrdinalIgnoreCase))
        {
            AddSubtitleTrack(info, "Advanced SubStation Alpha");
            return false;
        }
        else if (codecId.StartsWith("S_TEXT/SSA", StringComparison.OrdinalIgnoreCase))
        {
            AddSubtitleTrack(info, "SubStation Alpha");
            return false;
        }
        else if (codecId.StartsWith("S_VOBSUB", StringComparison.OrdinalIgnoreCase))
        {
            AddSubtitleTrack(info, "VobSub");
            return false;
        }
        else if (codecId.StartsWith("S_HDMV/PGS", StringComparison.OrdinalIgnoreCase))
        {
            AddSubtitleTrack(info, "PGS Subtitles");
            return false;
        }
        else if (codecId.StartsWith("S_DVBSUB", StringComparison.OrdinalIgnoreCase))
        {
            AddSubtitleTrack(info, "DVB Subtitles");
            return false;
        }
        else if (codecId.StartsWith("S_TEXT/WEBVTT", StringComparison.OrdinalIgnoreCase) ||
                codecId.StartsWith("S_TEXT/VTT", StringComparison.OrdinalIgnoreCase))
        {
            AddSubtitleTrack(info, "WebVTT");
            return false;
        }
        else if (codecId.StartsWith("S_TEXT/USF", StringComparison.OrdinalIgnoreCase))
        {
            AddSubtitleTrack(info, "Universal Subtitle Format");
            return false;
        }
        else if (codecId.StartsWith("S_KATE", StringComparison.OrdinalIgnoreCase))
        {
            AddSubtitleTrack(info, "Kate Subtitles");
            return false;
        }
        else if (codecId.StartsWith("S_", StringComparison.OrdinalIgnoreCase))
        {
            AddSubtitleTrack(info, codecId);
            return false;
        }

        // Video Codec Identifiers
        else if (codecId.StartsWith("V_MPEGH/ISO/HEVC", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrEmpty(info.VideoCodec))
            {
                info.VideoCodec = "HEVC (H.265)";
            }

            return false;
        }
        else if (codecId.StartsWith("V_AV1", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrEmpty(info.VideoCodec))
            {
                info.VideoCodec = "AV1";
            }

            return false;
        }
        else if (codecId.StartsWith("V_VP9", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrEmpty(info.VideoCodec))
            {
                info.VideoCodec = "VP9";
            }

            return false;
        }
        else if (codecId.StartsWith("V_VP8", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrEmpty(info.VideoCodec))
            {
                info.VideoCodec = "VP8";
            }

            return false;
        }
        else if (codecId.StartsWith("V_MPEG4/ISO/AVC", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrEmpty(info.VideoCodec))
            {
                info.VideoCodec = "H.264";
            }

            return false;
        }
        else if (codecId.StartsWith("V_MPEG4/ISO/ASP", StringComparison.OrdinalIgnoreCase) ||
                codecId.StartsWith("V_MS/VFW/FOURCC", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrEmpty(info.VideoCodec))
            {
                info.VideoCodec = "MPEG-4";
            }

            return false;
        }
        else if (codecId.StartsWith("V_MPEG2", StringComparison.OrdinalIgnoreCase) ||
                codecId.StartsWith("V_MPEG1", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrEmpty(info.VideoCodec))
            {
                info.VideoCodec = "MPEG-2";
            }

            return false;
        }

        // Audio Codec Identifiers (Guarded with priority / fidelity score)
        else if (codecId.StartsWith("A_TRUEHD", StringComparison.OrdinalIgnoreCase) ||
                codecId.StartsWith("A_MLP", StringComparison.OrdinalIgnoreCase))
        {
            var isAtmos = !string.IsNullOrEmpty(trackName) && Regex.IsMatch(trackName, @"\bATMOS\b", RegexOptions.IgnoreCase, TimeSpan.FromSeconds(2));
            return ApplyAudioCodec(info, isAtmos ? "Dolby TrueHD / Atmos" : "Dolby TrueHD", null, 50);
        }
        else if (codecId.StartsWith("A_DTS/X", StringComparison.OrdinalIgnoreCase))
        {
            return ApplyAudioCodec(info, "DTS:X", null, 46);
        }
        else if (codecId.StartsWith("A_DTS/HD", StringComparison.OrdinalIgnoreCase) ||
                codecId.StartsWith("A_DTS-HD", StringComparison.OrdinalIgnoreCase) ||
                codecId.StartsWith("A_DTS/LOSSLESS", StringComparison.OrdinalIgnoreCase))
        {
            return ApplyAudioCodec(info, "DTS-HD MA", null, 45);
        }
        else if (codecId.StartsWith("A_EAC3/JOC", StringComparison.OrdinalIgnoreCase) ||
                codecId.StartsWith("A_EAC3-JOC", StringComparison.OrdinalIgnoreCase))
        {
            return ApplyAudioCodec(info, "Dolby Atmos", null, 48);
        }
        else if (codecId.StartsWith("A_EAC3", StringComparison.OrdinalIgnoreCase) ||
                codecId.StartsWith("A_EAC-3", StringComparison.OrdinalIgnoreCase) ||
                codecId.StartsWith("A_DDP", StringComparison.OrdinalIgnoreCase))
        {
            if (!string.IsNullOrEmpty(trackName) && Regex.IsMatch(trackName, @"\b(ATMOS|JOC)\b", RegexOptions.IgnoreCase, TimeSpan.FromSeconds(2)))
            {
                return ApplyAudioCodec(info, "Dolby Atmos", null, 48);
            }

            return ApplyAudioCodec(info, "E-AC3 / Dolby Digital Plus", null, 25);
        }
        else if (codecId.StartsWith("A_DTS", StringComparison.OrdinalIgnoreCase))
        {
            return ApplyAudioCodec(info, "DTS", null, 20);
        }
        else if (codecId.StartsWith("A_AC3", StringComparison.OrdinalIgnoreCase))
        {
            return ApplyAudioCodec(info, "AC3 / Dolby Digital", null, 15);
        }
        else if (codecId.StartsWith("A_FLAC", StringComparison.OrdinalIgnoreCase))
        {
            return ApplyAudioCodec(info, "FLAC", null, 35);
        }
        else if (codecId.StartsWith("A_ALAC", StringComparison.OrdinalIgnoreCase))
        {
            return ApplyAudioCodec(info, "Apple Lossless (ALAC)", null, 35);
        }
        else if (codecId.StartsWith("A_OPUS", StringComparison.OrdinalIgnoreCase))
        {
            return ApplyAudioCodec(info, "Opus", null, 12);
        }
        else if (codecId.StartsWith("A_AAC", StringComparison.OrdinalIgnoreCase))
        {
            return ApplyAudioCodec(info, "AAC", null, 10);
        }
        else if (codecId.StartsWith("A_VORBIS", StringComparison.OrdinalIgnoreCase))
        {
            return ApplyAudioCodec(info, "Vorbis", null, 8);
        }
        else if (codecId.StartsWith("A_MPEG/L3", StringComparison.OrdinalIgnoreCase) ||
                codecId.StartsWith("A_MPEG/L2", StringComparison.OrdinalIgnoreCase) ||
                codecId.StartsWith("A_MPEG/L1", StringComparison.OrdinalIgnoreCase) ||
                codecId.StartsWith("A_MP3", StringComparison.OrdinalIgnoreCase))
        {
            return ApplyAudioCodec(info, "MP3", null, 5);
        }
        else if (codecId.StartsWith("A_PCM", StringComparison.OrdinalIgnoreCase))
        {
            return ApplyAudioCodec(info, "PCM", null, 5);
        }

        return false;
    }

    private static void AddSubtitleTrack(MediaContainerInfo info, string subtitleName)
    {
        if (!string.IsNullOrWhiteSpace(subtitleName) && !info.SubtitleTracks.Contains(subtitleName))
        {
            info.SubtitleTracks.Add(subtitleName);
        }
    }

    private static int GetAudioCodecScore(string codec)
    {
        if (string.IsNullOrWhiteSpace(codec))
        {
            return 0;
        }

        if (codec.Contains("Atmos", StringComparison.OrdinalIgnoreCase))
        {
            return 50;
        }

        if (codec.Contains("TrueHD", StringComparison.OrdinalIgnoreCase))
        {
            return 49;
        }

        if (codec.Contains("DTS:X", StringComparison.OrdinalIgnoreCase))
        {
            return 46;
        }

        if (codec.Contains("DTS-HD", StringComparison.OrdinalIgnoreCase))
        {
            return 45;
        }

        if (codec.Contains("FLAC", StringComparison.OrdinalIgnoreCase) ||
            codec.Contains("ALAC", StringComparison.OrdinalIgnoreCase) ||
            codec.Contains("Apple Lossless", StringComparison.OrdinalIgnoreCase))
        {
            return 35;
        }

        if (codec.Contains("E-AC3", StringComparison.OrdinalIgnoreCase) ||
            codec.Contains("Dolby Digital Plus", StringComparison.OrdinalIgnoreCase) ||
            codec.Contains("DD+", StringComparison.OrdinalIgnoreCase) ||
            codec.Contains("EAC3", StringComparison.OrdinalIgnoreCase))
        {
            return 25;
        }

        if (codec.Contains("DTS", StringComparison.OrdinalIgnoreCase))
        {
            return 20;
        }

        if (codec.Contains("AC3", StringComparison.OrdinalIgnoreCase) ||
            codec.Contains("Dolby Digital", StringComparison.OrdinalIgnoreCase))
        {
            return 15;
        }

        if (codec.Contains("Opus", StringComparison.OrdinalIgnoreCase))
        {
            return 12;
        }

        if (codec.Contains("AAC", StringComparison.OrdinalIgnoreCase))
        {
            return 10;
        }

        if (codec.Contains("Vorbis", StringComparison.OrdinalIgnoreCase))
        {
            return 8;
        }

        if (codec.Contains("MP3", StringComparison.OrdinalIgnoreCase) ||
            codec.Contains("MPEG", StringComparison.OrdinalIgnoreCase) ||
            codec.Contains("PCM", StringComparison.OrdinalIgnoreCase))
        {
            return 5;
        }

        return 1;
    }

    private static bool ApplyAudioCodec(MediaContainerInfo info, string codecName, string defaultChannels, int incomingScore = -1)
    {
        if (string.IsNullOrWhiteSpace(codecName))
        {
            return false;
        }

        if (incomingScore < 0)
        {
            incomingScore = GetAudioCodecScore(codecName);
        }

        var currentScore = GetAudioCodecScore(info.AudioCodec);

        if (currentScore == 0 || incomingScore > currentScore)
        {
            info.AudioCodec = codecName;
            if (!string.IsNullOrEmpty(defaultChannels))
            {
                info.AudioChannels = defaultChannels;
            }

            return true;
        }
        else if (string.IsNullOrEmpty(info.AudioChannels) && !string.IsNullOrEmpty(defaultChannels))
        {
            info.AudioChannels = defaultChannels;
        }

        return false;
    }

    private static bool IsIsoOrUdf(byte[] header, int bytesRead)
    {
        if (header == null || bytesRead < 32768 + 6)
        {
            return false;
        }

        for (var sectorOffset = 32768; sectorOffset + 6 <= bytesRead; sectorOffset += 2048)
        {
            var span1 = header.AsSpan(sectorOffset + 1, 5);
            if (span1.SequenceEqual("CD001"u8) ||
                span1.SequenceEqual("BEA01"u8) ||
                span1.SequenceEqual("NSR02"u8) ||
                span1.SequenceEqual("NSR03"u8))
            {
                return true;
            }

            var span0 = header.AsSpan(sectorOffset, 5);
            if (span0.SequenceEqual("CD001"u8) ||
                span0.SequenceEqual("BEA01"u8) ||
                span0.SequenceEqual("NSR02"u8) ||
                span0.SequenceEqual("NSR03"u8))
            {
                return true;
            }
        }

        return false;
    }

    private static MediaContainerInfo InspectIso(string fileName)
    {
        var info = new MediaContainerInfo
        {
            ContainerFormat = "ISO",
        };

        ApplyFilenameHints(info, fileName);
        return info;
    }

    private static void AddParsedSubtitleTrack(
        MediaContainerInfo info,
        string language,
        string languageIetf,
        string trackName,
        string codecId)
    {
        string lang = null;
        if (!string.IsNullOrWhiteSpace(language) && !language.Equals("und", StringComparison.OrdinalIgnoreCase))
        {
            lang = language.Trim();
        }
        else if (!string.IsNullOrWhiteSpace(languageIetf) && !languageIetf.Equals("und", StringComparison.OrdinalIgnoreCase))
        {
            lang = languageIetf.Trim();
        }

        string subLabel;
        if (!string.IsNullOrWhiteSpace(lang))
        {
            if (!string.IsNullOrWhiteSpace(trackName))
            {
                subLabel = $"{lang} ({trackName.Trim()})";
            }
            else
            {
                subLabel = lang;
            }
        }
        else if (!string.IsNullOrWhiteSpace(trackName))
        {
            subLabel = trackName.Trim();
        }
        else if (!string.IsNullOrWhiteSpace(codecId))
        {
            subLabel = FormatSubtitleCodec(codecId.Trim());
        }
        else if (!string.IsNullOrWhiteSpace(language))
        {
            subLabel = language.Trim();
        }
        else
        {
            subLabel = "Subtitle";
        }

        if (!string.IsNullOrWhiteSpace(subLabel) && !info.SubtitleTracks.Contains(subLabel))
        {
            info.SubtitleTracks.Add(subLabel);
        }
    }

    private static string FormatSubtitleCodec(string codecId)
    {
        if (string.IsNullOrWhiteSpace(codecId))
        {
            return "Subtitle";
        }

        if (codecId.StartsWith("S_TEXT/UTF8", StringComparison.OrdinalIgnoreCase) ||
            codecId.StartsWith("S_TEXT/ASCII", StringComparison.OrdinalIgnoreCase))
        {
            return "SubRip (SRT)";
        }

        if (codecId.StartsWith("S_TEXT/ASS", StringComparison.OrdinalIgnoreCase))
        {
            return "Advanced SubStation Alpha";
        }

        if (codecId.StartsWith("S_TEXT/SSA", StringComparison.OrdinalIgnoreCase))
        {
            return "SubStation Alpha";
        }

        if (codecId.StartsWith("S_VOBSUB", StringComparison.OrdinalIgnoreCase))
        {
            return "VobSub";
        }

        if (codecId.StartsWith("S_HDMV/PGS", StringComparison.OrdinalIgnoreCase))
        {
            return "PGS Subtitles";
        }

        if (codecId.StartsWith("S_DVBSUB", StringComparison.OrdinalIgnoreCase))
        {
            return "DVB Subtitles";
        }

        if (codecId.StartsWith("S_TEXT/WEBVTT", StringComparison.OrdinalIgnoreCase) ||
            codecId.StartsWith("S_TEXT/VTT", StringComparison.OrdinalIgnoreCase))
        {
            return "WebVTT";
        }

        if (codecId.StartsWith("S_TEXT/USF", StringComparison.OrdinalIgnoreCase))
        {
            return "Universal Subtitle Format";
        }

        if (codecId.StartsWith("S_KATE", StringComparison.OrdinalIgnoreCase))
        {
            return "Kate Subtitles";
        }

        return codecId;
    }

    private static void ApplyEbmlAudioTrack(
        MediaContainerInfo info,
        string codecId,
        string trackName,
        int channels,
        ref EbmlParserContext context)
    {
        if (string.IsNullOrWhiteSpace(codecId))
        {
            return;
        }

        string codecName;
        int score;

        if (codecId.StartsWith("A_TRUEHD", StringComparison.OrdinalIgnoreCase) ||
            codecId.StartsWith("A_MLP", StringComparison.OrdinalIgnoreCase))
        {
            var isAtmos = !string.IsNullOrEmpty(trackName) && Regex.IsMatch(trackName, @"\bATMOS\b", RegexOptions.IgnoreCase, TimeSpan.FromSeconds(2));
            codecName = isAtmos ? "Dolby TrueHD / Atmos" : "Dolby TrueHD";
            score = 50;
        }
        else if (codecId.StartsWith("A_DTS/X", StringComparison.OrdinalIgnoreCase) ||
                codecId.StartsWith("A_DTS-X", StringComparison.OrdinalIgnoreCase))
        {
            codecName = "DTS:X";
            score = 46;
        }
        else if (codecId.StartsWith("A_DTS/HD", StringComparison.OrdinalIgnoreCase) ||
                codecId.StartsWith("A_DTS-HD", StringComparison.OrdinalIgnoreCase) ||
                codecId.StartsWith("A_DTS/LOSSLESS", StringComparison.OrdinalIgnoreCase))
        {
            codecName = "DTS-HD MA";
            score = 45;
        }
        else if (codecId.StartsWith("A_EAC3/JOC", StringComparison.OrdinalIgnoreCase) ||
                codecId.StartsWith("A_EAC3-JOC", StringComparison.OrdinalIgnoreCase))
        {
            codecName = "Dolby Atmos";
            score = 48;
        }
        else if (codecId.StartsWith("A_EAC3", StringComparison.OrdinalIgnoreCase))
        {
            if (!string.IsNullOrEmpty(trackName) && Regex.IsMatch(trackName, @"\b(ATMOS|JOC)\b", RegexOptions.IgnoreCase, TimeSpan.FromSeconds(2)))
            {
                codecName = "Dolby Atmos";
                score = 48;
            }
            else
            {
                codecName = "E-AC3 / Dolby Digital Plus";
                score = 25;
            }
        }
        else if (codecId.StartsWith("A_DTS", StringComparison.OrdinalIgnoreCase))
        {
            codecName = "DTS";
            score = 20;
        }
        else if (codecId.StartsWith("A_AC3", StringComparison.OrdinalIgnoreCase))
        {
            codecName = "AC3 / Dolby Digital";
            score = 15;
        }
        else if (codecId.StartsWith("A_FLAC", StringComparison.OrdinalIgnoreCase))
        {
            codecName = "FLAC";
            score = 35;
        }
        else if (codecId.StartsWith("A_ALAC", StringComparison.OrdinalIgnoreCase))
        {
            codecName = "Apple Lossless (ALAC)";
            score = 35;
        }
        else if (codecId.StartsWith("A_OPUS", StringComparison.OrdinalIgnoreCase))
        {
            codecName = "Opus";
            score = 12;
        }
        else if (codecId.StartsWith("A_AAC", StringComparison.OrdinalIgnoreCase))
        {
            codecName = "AAC";
            score = 10;
        }
        else if (codecId.StartsWith("A_VORBIS", StringComparison.OrdinalIgnoreCase))
        {
            codecName = "Vorbis";
            score = 8;
        }
        else if (codecId.StartsWith("A_MPEG/L3", StringComparison.OrdinalIgnoreCase))
        {
            codecName = "MP3";
            score = 5;
        }
        else if (codecId.StartsWith("A_PCM", StringComparison.OrdinalIgnoreCase))
        {
            codecName = "PCM";
            score = 5;
        }
        else
        {
            codecName = codecId;
            score = 1;
        }

        var formattedChannels = channels > 0 ? FormatAudioChannels(channels) : null;
        context.IsCurrentAudioTrackAccepted = ApplyAudioCodec(info, codecName, formattedChannels, score);
    }

    private static void ApplyVideoCodecId(MediaContainerInfo info, string codecId)
    {
        if (string.IsNullOrWhiteSpace(codecId))
        {
            return;
        }

        if (codecId.StartsWith("V_MPEGH/ISO/HEVC", StringComparison.OrdinalIgnoreCase))
        {
            info.VideoCodec = "HEVC (H.265)";
        }
        else if (codecId.StartsWith("V_AV1", StringComparison.OrdinalIgnoreCase))
        {
            info.VideoCodec = "AV1";
        }
        else if (codecId.StartsWith("V_VP9", StringComparison.OrdinalIgnoreCase))
        {
            info.VideoCodec = "VP9";
        }
        else if (codecId.StartsWith("V_VP8", StringComparison.OrdinalIgnoreCase))
        {
            info.VideoCodec = "VP8";
        }
        else if (codecId.StartsWith("V_MPEG4/ISO/AVC", StringComparison.OrdinalIgnoreCase))
        {
            info.VideoCodec = "H.264";
        }
        else if (codecId.StartsWith("V_MPEG4/ISO/ASP", StringComparison.OrdinalIgnoreCase) ||
                codecId.StartsWith("V_MS/VFW/FOURCC", StringComparison.OrdinalIgnoreCase))
        {
            info.VideoCodec = "MPEG-4";
        }
        else if (codecId.StartsWith("V_MPEG2", StringComparison.OrdinalIgnoreCase) ||
                codecId.StartsWith("V_MPEG1", StringComparison.OrdinalIgnoreCase))
        {
            info.VideoCodec = "MPEG-2";
        }
        else
        {
            info.VideoCodec = codecId;
        }
    }

    private static MediaContainerInfo InspectMp4(Stream stream, byte[] header, string fileName)
    {
        var info = new MediaContainerInfo
        {
            ContainerFormat = "MP4",
        };

        if (stream != null && stream.CanSeek)
        {
            var originalPos = stream.Position;
            try
            {
                stream.Seek(0, SeekOrigin.Begin);
                ParseMp4Stream(stream, info);
            }
            catch (Exception ex)
            {
                StaticLogger.Trace(ex, "MP4 stream parse failed on corrupted box");
            }
            finally
            {
                stream.Seek(originalPos, SeekOrigin.Begin);
            }
        }
        else if (header != null && header.Length > 0)
        {
            try
            {
                using var ms = new MemoryStream(header);
                ParseMp4Stream(ms, info);
            }
            catch (Exception ex)
            {
                StaticLogger.Trace(ex, "MP4 header parse failed on corrupted box");
            }
        }

        ApplyFilenameHints(info, fileName);
        return info;
    }

    private static void ParseMp4Stream(Stream stream, MediaContainerInfo info)
    {
        var headerBuf = new byte[16];
        var streamLength = stream.Length;

        while (stream.Position + 8 <= streamLength)
        {
            var boxStartPos = stream.Position;
            var read = stream.Read(headerBuf, 0, 8);
            if (read < 8)
            {
                break;
            }

            var size32 = ((uint)headerBuf[0] << 24) | ((uint)headerBuf[1] << 16) | ((uint)headerBuf[2] << 8) | headerBuf[3];
            var boxType = System.Text.Encoding.ASCII.GetString(headerBuf, 4, 4);

            long boxSize;
            long headerSize = 8;

            if (size32 == 1)
            {
                if (stream.Position + 8 > streamLength)
                {
                    break;
                }

                var extRead = stream.Read(headerBuf, 8, 8);
                if (extRead < 8)
                {
                    break;
                }

                var size64 = ((ulong)headerBuf[8] << 56) |
                                ((ulong)headerBuf[9] << 48) |
                                ((ulong)headerBuf[10] << 40) |
                                ((ulong)headerBuf[11] << 32) |
                                ((ulong)headerBuf[12] << 24) |
                                ((ulong)headerBuf[13] << 16) |
                                ((ulong)headerBuf[14] << 8) |
                                headerBuf[15];

                boxSize = (long)size64;
                headerSize = 16;
            }
            else if (size32 == 0)
            {
                boxSize = streamLength - boxStartPos;
            }
            else
            {
                boxSize = size32;
            }

            if (boxSize < headerSize)
            {
                break;
            }

            var boxEndPos = boxStartPos + boxSize;

            if (boxType == "moov")
            {
                var payloadSize = boxSize - headerSize;
                var bytesToRead = (int)Math.Min(payloadSize, 32 * 1024 * 1024);
                var moovData = ArrayPool<byte>.Shared.Rent(bytesToRead);
                try
                {
                    var totalRead = 0;
                    while (totalRead < bytesToRead)
                    {
                        var r = stream.Read(moovData, totalRead, bytesToRead - totalRead);
                        if (r <= 0)
                        {
                            break;
                        }

                        totalRead += r;
                    }

                    ParseMp4Boxes(moovData, 0, totalRead, info);
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(moovData);
                }
            }
            else if (boxType == "ftyp")
            {
                var payloadSize = boxSize - headerSize;
                var bytesToRead = (int)Math.Min(payloadSize, 1024);
                var ftypData = new byte[bytesToRead];
                var totalRead = 0;
                while (totalRead < bytesToRead)
                {
                    var r = stream.Read(ftypData, totalRead, bytesToRead - totalRead);
                    if (r <= 0)
                    {
                        break;
                    }

                    totalRead += r;
                }

                ParseFtypBox(ftypData, 0, totalRead, info);
            }

            if (boxEndPos > streamLength)
            {
                break;
            }

            if (stream.CanSeek)
            {
                stream.Seek(boxEndPos, SeekOrigin.Begin);
            }
            else
            {
                break;
            }
        }
    }

    private static void ParseMp4Boxes(byte[] data, int offset, int limit, MediaContainerInfo info)
    {
        while (offset + 8 <= limit)
        {
            var boxStart = offset;
            var size32 = ((uint)data[offset] << 24) | ((uint)data[offset + 1] << 16) | ((uint)data[offset + 2] << 8) | data[offset + 3];
            var boxType = System.Text.Encoding.ASCII.GetString(data, offset + 4, 4);

            long boxSize;
            var headerSize = 8;

            if (size32 == 1)
            {
                if (offset + 16 > limit)
                {
                    break;
                }

                var size64 = ((ulong)data[offset + 8] << 56) |
                                ((ulong)data[offset + 9] << 48) |
                                ((ulong)data[offset + 10] << 40) |
                                ((ulong)data[offset + 11] << 32) |
                                ((ulong)data[offset + 12] << 24) |
                                ((ulong)data[offset + 13] << 16) |
                                ((ulong)data[offset + 14] << 8) |
                                data[offset + 15];
                boxSize = (long)size64;
                headerSize = 16;
            }
            else if (size32 == 0)
            {
                boxSize = limit - boxStart;
            }
            else
            {
                boxSize = size32;
            }

            if (boxSize < headerSize)
            {
                break;
            }

            var boxEnd = (int)Math.Min(boxStart + boxSize, limit);
            var payloadOffset = boxStart + headerSize;

            switch (boxType)
            {
                case "moov":
                case "trak":
                case "mdia":
                case "minf":
                case "stbl":
                    ParseMp4Boxes(data, payloadOffset, boxEnd, info);
                    break;

                case "tkhd":
                    ParseTkhd(data, payloadOffset, boxEnd, info);
                    break;

                case "stsd":
                    ParseStsd(data, payloadOffset, boxEnd, info);
                    break;

                case "ftyp":
                    ParseFtypBox(data, payloadOffset, boxEnd, info);
                    break;

                default:
                    // Other values carry no information we extract.
                    break;
            }

            offset = boxEnd;
        }
    }

    private static void ParseFtypBox(byte[] data, int offset, int limit, MediaContainerInfo info)
    {
        for (var i = offset; i + 4 <= limit; i += 4)
        {
            var brand = System.Text.Encoding.ASCII.GetString(data, i, 4);
            switch (brand)
            {
                case "hvc1":
                case "hev1":
                    if (string.IsNullOrEmpty(info.VideoCodec))
                    {
                        info.VideoCodec = "HEVC (H.265)";
                    }

                    break;

                case "av01":
                    if (string.IsNullOrEmpty(info.VideoCodec))
                    {
                        info.VideoCodec = "AV1";
                    }

                    break;

                case "vp09":
                    if (string.IsNullOrEmpty(info.VideoCodec))
                    {
                        info.VideoCodec = "VP9";
                    }

                    break;

                case "vp08":
                    if (string.IsNullOrEmpty(info.VideoCodec))
                    {
                        info.VideoCodec = "VP8";
                    }

                    break;

                case "avc1":
                case "avc3":
                    if (string.IsNullOrEmpty(info.VideoCodec))
                    {
                        info.VideoCodec = "H.264";
                    }

                    break;

                case "ec-3":
                case "ec+3":
                    if (string.IsNullOrEmpty(info.AudioCodec))
                    {
                        info.AudioCodec = "E-AC3 / Dolby Digital Plus";
                    }

                    break;

                case "ac-3":
                case "ac+3":
                    if (string.IsNullOrEmpty(info.AudioCodec))
                    {
                        info.AudioCodec = "AC3 / Dolby Digital";
                    }

                    break;

                case "alac":
                    if (string.IsNullOrEmpty(info.AudioCodec))
                    {
                        info.AudioCodec = "Apple Lossless (ALAC)";
                    }

                    break;

                case "mp4a":
                    if (string.IsNullOrEmpty(info.AudioCodec))
                    {
                        info.AudioCodec = "AAC";
                    }

                    break;

                case "Opus":
                case "opus":
                    if (string.IsNullOrEmpty(info.AudioCodec))
                    {
                        info.AudioCodec = "Opus";
                    }

                    break;

                case "fLaC":
                case "flac":
                    if (string.IsNullOrEmpty(info.AudioCodec))
                    {
                        info.AudioCodec = "FLAC";
                    }

                    break;

                default:
                    // Other values carry no information we extract.
                    break;
            }
        }
    }

    private static void ParseTkhd(byte[] data, int payloadOffset, int boxEnd, MediaContainerInfo info)
    {
        if (payloadOffset + 4 > boxEnd)
        {
            return;
        }

        var version = data[payloadOffset];
        var widthOffset = version == 1 ? payloadOffset + 88 : payloadOffset + 76;
        var heightOffset = widthOffset + 4;

        if (heightOffset + 4 <= boxEnd)
        {
            var wRaw = ((uint)data[widthOffset] << 24) | ((uint)data[widthOffset + 1] << 16) | ((uint)data[widthOffset + 2] << 8) | data[widthOffset + 3];
            var hRaw = ((uint)data[heightOffset] << 24) | ((uint)data[heightOffset + 1] << 16) | ((uint)data[heightOffset + 2] << 8) | data[heightOffset + 3];

            var width = (int)(wRaw >> 16);
            var height = (int)(hRaw >> 16);

            if (width > 0 && height > 0 && info.Width == 0)
            {
                info.Width = width;
                info.Height = height;
                ApplyResolution(info, width, height);
            }
        }
    }

    private static void ParseStsd(byte[] data, int payloadOffset, int boxEnd, MediaContainerInfo info)
    {
        if (payloadOffset + 8 > boxEnd)
        {
            return;
        }

        var entryCount = ((uint)data[payloadOffset + 4] << 24) | ((uint)data[payloadOffset + 5] << 16) | ((uint)data[payloadOffset + 6] << 8) | data[payloadOffset + 7];
        var entryOffset = payloadOffset + 8;

        for (var i = 0; i < entryCount && entryOffset + 8 <= boxEnd; i++)
        {
            var entrySize = ((uint)data[entryOffset] << 24) | ((uint)data[entryOffset + 1] << 16) | ((uint)data[entryOffset + 2] << 8) | data[entryOffset + 3];
            if (entrySize < 8 || entryOffset + entrySize > boxEnd)
            {
                break;
            }

            var format = System.Text.Encoding.ASCII.GetString(data, entryOffset + 4, 4);

            switch (format)
            {
                case "hvc1":
                case "hev1":
                    if (string.IsNullOrEmpty(info.VideoCodec))
                    {
                        info.VideoCodec = "HEVC (H.265)";
                    }

                    ExtractVisualSampleEntry(data, entryOffset, entrySize, info);
                    break;

                case "dvh1":
                case "dvhe":
                    if (string.IsNullOrEmpty(info.VideoCodec))
                    {
                        info.VideoCodec = "HEVC (H.265)";
                    }

                    info.HdrFormat = "Dolby Vision";
                    ExtractVisualSampleEntry(data, entryOffset, entrySize, info);
                    break;

                case "av01":
                    if (string.IsNullOrEmpty(info.VideoCodec))
                    {
                        info.VideoCodec = "AV1";
                    }

                    ExtractVisualSampleEntry(data, entryOffset, entrySize, info);
                    break;

                case "vp09":
                    if (string.IsNullOrEmpty(info.VideoCodec))
                    {
                        info.VideoCodec = "VP9";
                    }

                    ExtractVisualSampleEntry(data, entryOffset, entrySize, info);
                    break;

                case "vp08":
                    if (string.IsNullOrEmpty(info.VideoCodec))
                    {
                        info.VideoCodec = "VP8";
                    }

                    ExtractVisualSampleEntry(data, entryOffset, entrySize, info);
                    break;

                case "avc1":
                case "avc3":
                    if (string.IsNullOrEmpty(info.VideoCodec))
                    {
                        info.VideoCodec = "H.264";
                    }

                    ExtractVisualSampleEntry(data, entryOffset, entrySize, info);
                    break;

                case "ec-3":
                case "ec+3":
                    ExtractAudioSampleEntry(data, entryOffset, entrySize, info, "E-AC3 / Dolby Digital Plus", null, 25);
                    break;

                case "ac-3":
                case "ac+3":
                    ExtractAudioSampleEntry(data, entryOffset, entrySize, info, "AC3 / Dolby Digital", null, 15);
                    break;

                case "alac":
                    ExtractAudioSampleEntry(data, entryOffset, entrySize, info, "Apple Lossless (ALAC)", null, 35);
                    break;

                case "mp4a":
                    ExtractAudioSampleEntry(data, entryOffset, entrySize, info, "AAC", null, 10);
                    break;

                case "Opus":
                case "opus":
                    ExtractAudioSampleEntry(data, entryOffset, entrySize, info, "Opus", null, 12);
                    break;

                case "fLaC":
                case "flac":
                    ExtractAudioSampleEntry(data, entryOffset, entrySize, info, "FLAC", null, 35);
                    break;

                case "dtsc":
                case "dtsh":
                case "dtsl":
                case "dtsx":
                case "DTS ":
                    var dtsName = format == "dtsx" ? "DTS:X" : (format == "dtsh" || format == "dtsl") ? "DTS-HD MA" : "DTS";
                    var dtsScore = format == "dtsx" ? 46 : (format == "dtsh" || format == "dtsl") ? 45 : 20;
                    ExtractAudioSampleEntry(data, entryOffset, entrySize, info, dtsName, null, dtsScore);
                    break;

                case "mlpa":
                    ExtractAudioSampleEntry(data, entryOffset, entrySize, info, "Dolby TrueHD", null, 50);
                    break;

                case "tx3g":
                case "wvtt":
                case "stpp":
                case "c608":
                case "c708":
                case "subp":
                    var subName = format switch
                    {
                        "tx3g" => "tx3g",
                        "wvtt" => "WebVTT",
                        "stpp" => "TTML",
                        "c608" => "CEA-608",
                        "c708" => "CEA-708",
                        "subp" => "VobSub",
                        _ => format,
                    };
                    AddSubtitleTrack(info, subName);
                    break;

                default:
                    // Other values carry no information we extract.
                    break;
            }

            entryOffset += (int)entrySize;
        }
    }

    private static void ExtractVisualSampleEntry(byte[] data, int entryOffset, uint entrySize, MediaContainerInfo info)
    {
        if (entrySize >= 36 && entryOffset + 36 <= data.Length)
        {
            var width = (ushort)((data[entryOffset + 32] << 8) | data[entryOffset + 33]);
            var height = (ushort)((data[entryOffset + 34] << 8) | data[entryOffset + 35]);

            if (width > 0 && height > 0 && info.Width == 0)
            {
                info.Width = width;
                info.Height = height;
                ApplyResolution(info, width, height);
            }
        }

        var hasDvBox = false;
        var hasHdr10 = false;
        var hasHdr10Plus = false;
        var hasHlg = false;

        // Search child boxes for HDR / Dolby Vision indicators
        var childOffset = entryOffset + 86;
        var childLimit = entryOffset + (int)entrySize;
        var dvProfile = 0;
        var elPresent = false;
        var compatId = 0;

        while (childOffset + 8 <= childLimit && childOffset + 8 <= data.Length)
        {
            var cSize = ((uint)data[childOffset] << 24) | ((uint)data[childOffset + 1] << 16) | ((uint)data[childOffset + 2] << 8) | data[childOffset + 3];
            if (cSize < 8 || childOffset + cSize > childLimit)
            {
                break;
            }

            var cType = System.Text.Encoding.ASCII.GetString(data, childOffset + 4, 4);
            if (cType == "dvcC" || cType == "dvvC")
            {
                hasDvBox = true;
                if (childOffset + 13 <= childLimit && childOffset + 13 <= data.Length)
                {
                    // DOVIDecoderConfigurationRecord packs profile(7), level(6), rpu, el, bl
                    // into the 16 bits after the version. el_present_flag is bit 1 of that
                    // low byte. Bit 0 is bl_present_flag. Compatibility id is the high 4 bits
                    // of the following byte (FFmpeg ff_isom_parse_dvcc_dvvc).
                    dvProfile = (data[childOffset + 10] >> 1) & 0x7F;
                    elPresent = (data[childOffset + 11] & 0x02) != 0;
                    compatId = (data[childOffset + 12] >> 4) & 0x0F;
                }
            }
            else if (cType == "hvcC" || cType == "avcC")
            {
                if (ParseHvcCForHdr10Plus(data, childOffset + 8, (int)cSize - 8) || ScanBufferForHdr10PlusSei(data, childOffset + 8, (int)cSize - 8))
                {
                    hasHdr10Plus = true;
                }
            }
            else if (cType == "colr" && childOffset + 16 <= childLimit && childOffset + 16 <= data.Length)
            {
                var colrType = System.Text.Encoding.ASCII.GetString(data, childOffset + 8, 4);
                if (colrType == "nclx")
                {
                    var primaries = (ushort)((data[childOffset + 12] << 8) | data[childOffset + 13]);
                    var transferChar = (ushort)((data[childOffset + 14] << 8) | data[childOffset + 15]);
                    if (transferChar == 16)
                    {
                        hasHdr10 = true;
                    }
                    else if (transferChar == 18)
                    {
                        hasHlg = true;
                    }
                    else if (primaries == 9 && !hasHdr10 && !hasHlg && transferChar == 0)
                    {
                        // Fallback only if transfer characteristic is unspecified/unknown
                        hasHdr10 = true;
                    }
                }
            }

            childOffset += (int)cSize;
        }

        if (!hasHdr10Plus && ScanBufferForHdr10PlusSei(data, entryOffset, (int)entrySize))
        {
            hasHdr10Plus = true;
        }

        if (info.HdrFormat == "Dolby Vision")
        {
            hasDvBox = true;
        }

        if (hasDvBox)
        {
            if (dvProfile == 5)
            {
                info.HdrFormat = "Dolby Vision (Profile 5)";
            }
            else if (dvProfile == 7)
            {
                info.HdrFormat = elPresent ? "Dolby Vision (Profile 7 FEL)" : "Dolby Vision (Profile 7 MEL)";
            }
            else if (dvProfile == 8)
            {
                if (hasHdr10Plus)
                {
                    info.HdrFormat = "Dolby Vision / HDR10+ (Profile 8.1)";
                }
                else if (compatId == 1 || hasHdr10 || compatId == 0)
                {
                    info.HdrFormat = "Dolby Vision / HDR10 (Profile 8.1)";
                }
                else if (compatId == 2)
                {
                    info.HdrFormat = "Dolby Vision / SDR (Profile 8.2)";
                }
                else if (compatId == 4 || hasHlg)
                {
                    info.HdrFormat = "Dolby Vision / HLG (Profile 8.4)";
                }
                else
                {
                    info.HdrFormat = "Dolby Vision (Profile 8)";
                }
            }
            else if (dvProfile > 0)
            {
                info.HdrFormat = $"Dolby Vision (Profile {dvProfile})";
            }
            else if (hasHdr10Plus)
            {
                info.HdrFormat = "Dolby Vision / HDR10+";
            }
            else if (hasHdr10)
            {
                info.HdrFormat = "Dolby Vision / HDR10";
            }
            else if (hasHlg)
            {
                info.HdrFormat = "Dolby Vision / HLG";
            }
            else
            {
                info.HdrFormat = "Dolby Vision";
            }
        }
        else if (hasHdr10Plus)
        {
            info.HdrFormat = "HDR10+";
        }
        else if (hasHdr10)
        {
            info.HdrFormat = "HDR10";
        }
        else if (hasHlg)
        {
            info.HdrFormat = "HLG";
        }
    }

    private static void ExtractAudioSampleEntry(byte[] data, int entryOffset, uint entrySize, MediaContainerInfo info, string codecName, string defaultChannels, int incomingScore = -1)
    {
        string channels = null;
        var sampleRate = 0;
        var bitDepth = 0;

        if (entrySize >= 36 && entryOffset + 36 <= data.Length)
        {
            var channelCount = (ushort)((data[entryOffset + 24] << 8) | data[entryOffset + 25]);
            var sampleSize = (ushort)((data[entryOffset + 26] << 8) | data[entryOffset + 27]);
            var sampleRateRaw = ((uint)data[entryOffset + 32] << 24) | ((uint)data[entryOffset + 33] << 16) | ((uint)data[entryOffset + 34] << 8) | data[entryOffset + 35];
            sampleRate = (int)(sampleRateRaw >> 16);

            if (channelCount > 0)
            {
                channels = FormatAudioChannels(channelCount);
            }

            if (sampleSize > 0)
            {
                bitDepth = sampleSize;
            }
        }

        if (entrySize > 36)
        {
            var childOffset = entryOffset + 36;
            var childLimit = entryOffset + (int)entrySize;
            if (TryGetMp4Ac3ChannelCount(data, childOffset, childLimit, out var ac3ChannelCount))
            {
                channels = FormatAudioChannels(ac3ChannelCount);
            }
        }

        if (string.IsNullOrEmpty(channels) && !string.IsNullOrEmpty(defaultChannels))
        {
            channels = defaultChannels;
        }

        if (incomingScore < 0)
        {
            incomingScore = GetAudioCodecScore(codecName);
        }

        var currentScore = GetAudioCodecScore(info.AudioCodec);

        if (currentScore == 0 || incomingScore > currentScore)
        {
            info.AudioCodec = codecName;
            if (!string.IsNullOrEmpty(channels))
            {
                info.AudioChannels = channels;
            }

            if (sampleRate > 0)
            {
                info.AudioSampleRate = sampleRate;
            }

            if (bitDepth > 0)
            {
                info.AudioBitDepth = bitDepth;
            }
        }
        else
        {
            if (string.IsNullOrEmpty(info.AudioChannels) && !string.IsNullOrEmpty(channels))
            {
                info.AudioChannels = channels;
            }

            if (info.AudioSampleRate == 0 && sampleRate > 0)
            {
                info.AudioSampleRate = sampleRate;
            }

            if (info.AudioBitDepth == 0 && bitDepth > 0)
            {
                info.AudioBitDepth = bitDepth;
            }
        }
    }

    public static void DeriveResolutionFromDimensions(MediaContainerInfo info, int width, int height)
    {
        if (width >= 3800 || height >= 2100)
        {
            info.Resolution = "4K UHD (2160p)";
        }
        else if (height >= 1400 && width >= 2500)
        {
            info.Resolution = "1440p";
        }
        else if (width >= 1900 || height >= 1000)
        {
            info.Resolution = "1080p";
        }
        else if (width >= 1200 || height >= 700)
        {
            info.Resolution = "720p";
        }
        else if (height >= 500 || (width >= 700 && height >= 500))
        {
            info.Resolution = "576p";
        }
        else if (width >= 640 || height >= 400)
        {
            info.Resolution = "480p";
        }
    }

    private static void ApplyResolution(MediaContainerInfo info, int width, int height)
    {
        if (string.IsNullOrEmpty(info.Resolution))
        {
            DeriveResolutionFromDimensions(info, width, height);
        }
    }

    private static MediaContainerInfo InspectFlac(byte[] header)
    {
        var info = new MediaContainerInfo
        {
            ContainerFormat = "FLAC",
            AudioCodec = "FLAC",
        };

        if (header.Length >= 22)
        {
            var b18 = header[18];
            var b19 = header[19];
            var b20 = header[20];

            var sampleRate = (b18 << 12) | (b19 << 4) | (b20 >> 4);
            var channels = ((b20 >> 1) & 0x07) + 1;
            var bitsPerSample = (((b20 & 0x01) << 4) | (header[21] >> 4)) + 1;

            if (sampleRate > 0)
            {
                info.AudioSampleRate = sampleRate;
            }

            info.AudioChannels = FormatAudioChannels(channels);

            info.AudioBitDepth = bitsPerSample;

            if (header.Length >= 26)
            {
                var totalSamples = ((ulong)(header[21] & 0x0F) << 32) |
                                    ((ulong)header[22] << 24) |
                                    ((ulong)header[23] << 16) |
                                    ((ulong)header[24] << 8) |
                                    header[25];

                if (totalSamples > 0 && sampleRate > 0)
                {
                    info.DurationSeconds = (double)totalSamples / sampleRate;
                }
            }
        }

        return info;
    }

    private static MediaContainerInfo InspectAvi(byte[] header, string fileName)
    {
        var info = new MediaContainerInfo
        {
            ContainerFormat = "AVI",
        };

        if (header != null && header.Length >= 12)
        {
            ParseAviHeader(header, info);
        }

        if (header != null)
        {
            var text = System.Text.Encoding.ASCII.GetString(header);

            if (string.IsNullOrEmpty(info.VideoCodec))
            {
                if (text.Contains("XVID", StringComparison.OrdinalIgnoreCase) ||
                    text.Contains("DX50", StringComparison.OrdinalIgnoreCase) ||
                    text.Contains("DIVX", StringComparison.OrdinalIgnoreCase))
                {
                    info.VideoCodec = "Xvid / MPEG-4";
                }
                else if (text.Contains("H264", StringComparison.OrdinalIgnoreCase) ||
                        text.Contains("AVC1", StringComparison.OrdinalIgnoreCase))
                {
                    info.VideoCodec = "H.264";
                }
                else if (text.Contains("HEVC", StringComparison.OrdinalIgnoreCase) ||
                        text.Contains("H265", StringComparison.OrdinalIgnoreCase))
                {
                    info.VideoCodec = "HEVC (H.265)";
                }
            }

            if (string.IsNullOrEmpty(info.AudioCodec) && text.Contains("AC3", StringComparison.OrdinalIgnoreCase))
            {
                ApplyAudioCodec(info, "AC3", "5.1", 15);
            }
        }

        if (string.IsNullOrEmpty(info.Resolution) && info.Width > 0)
        {
            ApplyResolution(info, info.Width, info.Height);
        }

        ApplyFilenameHints(info, fileName);
        return info;
    }

    private static MediaContainerInfo InspectWav(byte[] header, string fileName)
    {
        var info = new MediaContainerInfo
        {
            ContainerFormat = "WAV",
            AudioCodec = "PCM",
            AudioChannels = "2.0",
            AudioBitDepth = 16,
            AudioSampleRate = 44100,
        };

        var offset = 12;
        while (offset + 8 <= header.Length)
        {
            var chunkId0 = (char)header[offset];
            var chunkId1 = (char)header[offset + 1];
            var chunkId2 = (char)header[offset + 2];
            var chunkId3 = (char)header[offset + 3];

            var chunkSize = (uint)(header[offset + 4] |
                                    (header[offset + 5] << 8) |
                                    (header[offset + 6] << 16) |
                                    (header[offset + 7] << 24));

            if (chunkId0 == 'f' && chunkId1 == 'm' && chunkId2 == 't' && chunkId3 == ' ')
            {
                var fmtOffset = offset + 8;
                var fmtAvailable = Math.Min((int)chunkSize, header.Length - fmtOffset);

                if (fmtAvailable >= 2)
                {
                    var formatTag = (ushort)(header[fmtOffset] | (header[fmtOffset + 1] << 8));
                    info.AudioCodec = formatTag switch
                    {
                        1 => "PCM",
                        3 => "IEEE Float",
                        6 => "ALaw",
                        7 => "MuLaw",
                        0x0055 => "MP3",
                        0x00FF => "AAC",
                        0x2000 => "AC3",
                        0x2001 => "DTS",
                        0xFFFE => "PCM",
                        _ => "PCM",
                    };
                }

                if (fmtAvailable >= 4)
                {
                    var channels = (ushort)(header[fmtOffset + 2] | (header[fmtOffset + 3] << 8));
                    if (channels > 0)
                    {
                        info.AudioChannels = FormatAudioChannels(channels);
                    }
                }

                if (fmtAvailable >= 8)
                {
                    var sampleRate = (uint)(header[fmtOffset + 4] |
                                            (header[fmtOffset + 5] << 8) |
                                            (header[fmtOffset + 6] << 16) |
                                            (header[fmtOffset + 7] << 24));
                    if (sampleRate > 0)
                    {
                        info.AudioSampleRate = (int)sampleRate;
                    }
                }

                if (fmtAvailable >= 16)
                {
                    var bitsPerSample = (ushort)(header[fmtOffset + 14] | (header[fmtOffset + 15] << 8));
                    if (bitsPerSample > 0)
                    {
                        info.AudioBitDepth = bitsPerSample;
                    }
                }

                break;
            }

            var nextOffset = offset + 8L + chunkSize + (chunkSize & 1);
            if (nextOffset <= offset || nextOffset > header.Length)
            {
                break;
            }

            offset = (int)nextOffset;
        }

        ApplyFilenameHints(info, fileName);
        return info;
    }

    private static void ParseAviHeader(byte[] header, MediaContainerInfo info)
    {
        if (header.Length < 12)
        {
            return;
        }

        if (header[0] != 'R' || header[1] != 'I' || header[2] != 'F' || header[3] != 'F' ||
            header[8] != 'A' || header[9] != 'V' || header[10] != 'I' || header[11] != ' ')
        {
            return;
        }

        var offset = 12;
        var limit = header.Length;
        string currentStreamType = null;

        ParseRiffChunks(header, offset, limit, info, ref currentStreamType);
    }

    private static void ParseRiffChunks(byte[] data, int startOffset, int endOffset, MediaContainerInfo info, ref string currentStreamType)
    {
        var offset = startOffset;
        while (offset + 8 <= endOffset)
        {
            var fourCC = System.Text.Encoding.ASCII.GetString(data, offset, 4);
            var chunkSize = BitConverter.ToUInt32(data, offset + 4);
            var dataOffset = offset + 8;
            var chunkEnd = Math.Min(dataOffset + (int)Math.Min(chunkSize, (uint)(endOffset - dataOffset)), endOffset);

            if (fourCC == "LIST" && dataOffset + 4 <= endOffset)
            {
                var listType = System.Text.Encoding.ASCII.GetString(data, dataOffset, 4);
                if (listType == "hdrl" || listType == "strl")
                {
                    ParseRiffChunks(data, dataOffset + 4, chunkEnd, info, ref currentStreamType);
                }
            }
            else if (fourCC == "avih" && dataOffset + 40 <= endOffset)
            {
                var width = BitConverter.ToUInt32(data, dataOffset + 32);
                var height = BitConverter.ToUInt32(data, dataOffset + 36);
                if (info.Width == 0 && width > 0)
                {
                    info.Width = (int)width;
                    info.Height = (int)height;
                }
            }
            else if (fourCC == "strh" && dataOffset + 8 <= endOffset)
            {
                currentStreamType = System.Text.Encoding.ASCII.GetString(data, dataOffset, 4);
                var fccHandler = System.Text.Encoding.ASCII.GetString(data, dataOffset + 4, 4);

                if (currentStreamType == "vids" && string.IsNullOrEmpty(info.VideoCodec))
                {
                    ApplyAviVideoFourCC(info, fccHandler);
                }
            }
            else if (fourCC == "strf")
            {
                if (currentStreamType == "vids" && dataOffset + 40 <= endOffset)
                {
                    var biWidth = BitConverter.ToInt32(data, dataOffset + 4);
                    var biHeight = Math.Abs(BitConverter.ToInt32(data, dataOffset + 8));
                    if (info.Width == 0 && biWidth > 0)
                    {
                        info.Width = biWidth;
                        info.Height = biHeight;
                    }

                    var biCompression = System.Text.Encoding.ASCII.GetString(data, dataOffset + 16, 4);
                    if (string.IsNullOrEmpty(info.VideoCodec))
                    {
                        ApplyAviVideoFourCC(info, biCompression);
                    }
                }
                else if (currentStreamType == "auds" && dataOffset + 14 <= endOffset)
                {
                    var wFormatTag = BitConverter.ToUInt16(data, dataOffset);
                    var nChannels = BitConverter.ToUInt16(data, dataOffset + 2);
                    var nSamplesPerSec = BitConverter.ToUInt32(data, dataOffset + 4);
                    var wBitsPerSample = (chunkSize >= 16 && dataOffset + 16 <= endOffset)
                        ? BitConverter.ToUInt16(data, dataOffset + 14)
                        : (ushort)0;

                    var (codecName, score) = GetWaveFormatInfo(wFormatTag);
                    var channelsStr = FormatAudioChannels(nChannels);

                    if (!string.IsNullOrEmpty(codecName))
                    {
                        ApplyAudioCodec(info, codecName, channelsStr, score);
                    }
                    else if (!string.IsNullOrEmpty(channelsStr) && string.IsNullOrEmpty(info.AudioChannels))
                    {
                        info.AudioChannels = channelsStr;
                    }

                    if (info.AudioSampleRate == 0 && nSamplesPerSec > 0)
                    {
                        info.AudioSampleRate = (int)nSamplesPerSec;
                    }

                    if (info.AudioBitDepth == 0 && wBitsPerSample > 0)
                    {
                        info.AudioBitDepth = wBitsPerSample;
                    }
                }
            }

            var nextOffset = (long)dataOffset + chunkSize + ((chunkSize & 1) != 0 ? 1 : 0);
            if (nextOffset <= offset || nextOffset > endOffset)
            {
                break;
            }

            offset = (int)nextOffset;
        }
    }

    private static void ApplyAviVideoFourCC(MediaContainerInfo info, string fourCC)
    {
        if (string.IsNullOrWhiteSpace(fourCC))
        {
            return;
        }

        var upper = fourCC.ToUpperInvariant();
        if (upper.Contains("XVID") || upper.Contains("DIVX") || upper.Contains("DX50") || upper.Contains("MP4V") || upper.Contains("FMP4"))
        {
            info.VideoCodec = "Xvid / MPEG-4";
        }
        else if (upper.Contains("H264") || upper.Contains("AVC1") || upper.Contains("X264"))
        {
            info.VideoCodec = "H.264";
        }
        else if (upper.Contains("HEVC") || upper.Contains("H265") || upper.Contains("X265"))
        {
            info.VideoCodec = "HEVC (H.265)";
        }
        else if (upper.Contains("MJPG"))
        {
            info.VideoCodec = "Motion JPEG";
        }
    }

    private static (string CodecName, int Score) GetWaveFormatInfo(ushort wFormatTag)
    {
        return wFormatTag switch
        {
            0x0001 => ("PCM", 5),
            0x0055 => ("MP3", 5),
            0x2000 => ("AC3 / Dolby Digital", 15),
            0x2001 => ("DTS", 20),
            0x00FF or 0x1610 => ("AAC", 10),
            0x706D => ("Vorbis", 8),
            0xF1AC => ("FLAC", 35),
            0x0002 => ("ADPCM", 1),
            0x0006 => ("PCM A-law", 1),
            0x0007 => ("PCM mu-law", 1),
            0x0050 => ("MP2", 4),
            _ => (null, 0),
        };
    }

    private static MediaContainerInfo InspectMp3(byte[] header, string fileName)
    {
        var info = new MediaContainerInfo
        {
            ContainerFormat = "MP3",
            AudioCodec = "MP3",
        };

        ApplyFilenameHints(info, fileName);
        return info;
    }

    private static MediaContainerInfo InspectId3Tagged(byte[] header, int bytesRead, string fileName)
    {
        var ext = !string.IsNullOrWhiteSpace(fileName) ? Path.GetExtension(fileName).ToLowerInvariant() : string.Empty;

        var tagOffset = -1;
        if (bytesRead >= 10)
        {
            var tagSize = ((header[6] & 0x7F) << 21) |
                        ((header[7] & 0x7F) << 14) |
                        ((header[8] & 0x7F) << 7) |
                        (header[9] & 0x7F);

            var hasFooter = (header[5] & 0x10) != 0;
            tagOffset = 10 + tagSize + (hasFooter ? 10 : 0);
        }

        if (tagOffset > 0 && tagOffset < bytesRead)
        {
            var remainingBytes = bytesRead - tagOffset;

            // Check FLAC ('fLaC')
            if (remainingBytes >= 4 &&
                header[tagOffset] == 'f' && header[tagOffset + 1] == 'L' &&
                header[tagOffset + 2] == 'a' && header[tagOffset + 3] == 'C')
            {
                return InspectFlac(header.AsSpan(tagOffset).ToArray());
            }

            // Check WAV / AVI (RIFF)
            if (remainingBytes >= 12 &&
                header[tagOffset] == 'R' && header[tagOffset + 1] == 'I' &&
                header[tagOffset + 2] == 'F' && header[tagOffset + 3] == 'F')
            {
                if (header[tagOffset + 8] == 'W' && header[tagOffset + 9] == 'A' &&
                    header[tagOffset + 10] == 'V' && header[tagOffset + 11] == 'E')
                {
                    return InspectWav(header.AsSpan(tagOffset).ToArray(), fileName);
                }

                if (header[tagOffset + 8] == 'A' && header[tagOffset + 9] == 'V' &&
                    header[tagOffset + 10] == 'I' && header[tagOffset + 11] == ' ')
                {
                    return InspectAvi(header.AsSpan(tagOffset).ToArray(), fileName);
                }
            }

            // Check AAC (ADIF or ADTS frame sync 0xFFF...)
            if (remainingBytes >= 4 &&
                header[tagOffset] == 'A' && header[tagOffset + 1] == 'D' &&
                header[tagOffset + 2] == 'I' && header[tagOffset + 3] == 'F')
            {
                var info = new MediaContainerInfo
                {
                    ContainerFormat = "AAC",
                    AudioCodec = "AAC",
                };

                ApplyFilenameHints(info, fileName);
                return info;
            }

            if (remainingBytes >= 2 &&
                header[tagOffset] == 0xFF && (header[tagOffset + 1] & 0xF6) == 0xF0)
            {
                var info = new MediaContainerInfo
                {
                    ContainerFormat = "AAC",
                    AudioCodec = "AAC",
                };

                ApplyFilenameHints(info, fileName);
                return info;
            }

            // Check MP3 frame sync past ID3 tag
            if (remainingBytes >= 2 &&
                header[tagOffset] == 0xFF && (header[tagOffset + 1] & 0xE0) == 0xE0)
            {
                return InspectMp3(header.AsSpan(tagOffset).ToArray(), fileName);
            }
        }

        switch (ext)
        {
            case ".flac":
                return InspectFlac(Array.Empty<byte>());

            case ".wav":
                return InspectWav(Array.Empty<byte>(), fileName);

            case ".aac":
                var aacInfo = new MediaContainerInfo
                {
                    ContainerFormat = "AAC",
                    AudioCodec = "AAC",
                };

                ApplyFilenameHints(aacInfo, fileName);
                return aacInfo;

            default:
                return InspectMp3(header, fileName);
        }
    }

    public static MediaContainerInfo InspectByFileName(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return null;
        }

        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        var info = new MediaContainerInfo();

        switch (ext)
        {
            case ".mkv":
                info.ContainerFormat = "Matroska (MKV)";
                break;
            case ".mp4":
            case ".m4v":
                info.ContainerFormat = "MP4";
                break;
            case ".avi":
                info.ContainerFormat = "AVI";
                break;
            case ".flac":
                info.ContainerFormat = "FLAC";
                info.AudioCodec = "FLAC";
                return info;
            case ".mp3":
                info.ContainerFormat = "MP3";
                info.AudioCodec = "MP3";
                return info;
            case ".wav":
                info.ContainerFormat = "WAV";
                info.AudioCodec = "PCM";
                return info;
            case ".iso":
            case ".img":
                info.ContainerFormat = "ISO";
                break;
            default:
                return null;
        }

        ApplyFilenameHints(info, fileName);
        return info;
    }

    public static void ApplyFilenameHints(MediaContainerInfo info, string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName) || info == null)
        {
            return;
        }

        var upper = fileName.ToUpperInvariant();
        var normalized = Regex.Replace(upper, @"[._\-+\[\]\(\)]", " ", RegexOptions.None, TimeSpan.FromSeconds(2));

        // Resolution & Dimensions (only if missing)
        if (string.IsNullOrEmpty(info.Resolution))
        {
            if (Regex.IsMatch(normalized, @"\b(2160P|4K|UHD)\b", RegexOptions.None, TimeSpan.FromSeconds(2)))
            {
                info.Resolution = "4K UHD (2160p)";
                if (info.Width == 0)
                {
                    info.Width = 3840;
                }

                if (info.Height == 0)
                {
                    info.Height = 2160;
                }
            }
            else if (Regex.IsMatch(normalized, @"\b(1440P|QHD)\b", RegexOptions.None, TimeSpan.FromSeconds(2)))
            {
                info.Resolution = "1440p";
                if (info.Width == 0)
                {
                    info.Width = 2560;
                }

                if (info.Height == 0)
                {
                    info.Height = 1440;
                }
            }
            else if (Regex.IsMatch(normalized, @"\b(1080P|1080I|FHD)\b", RegexOptions.None, TimeSpan.FromSeconds(2)))
            {
                info.Resolution = "1080p";
                if (info.Width == 0)
                {
                    info.Width = 1920;
                }

                if (info.Height == 0)
                {
                    info.Height = 1080;
                }
            }
            else if (Regex.IsMatch(normalized, @"\b720P\b|(?<!\b(DTS|TRUE)\s+)\bHD\b", RegexOptions.None, TimeSpan.FromSeconds(2)))
            {
                info.Resolution = "720p";
                if (info.Width == 0)
                {
                    info.Width = 1280;
                }

                if (info.Height == 0)
                {
                    info.Height = 720;
                }
            }
            else if (Regex.IsMatch(normalized, @"\b(576P|576I|PAL)\b", RegexOptions.None, TimeSpan.FromSeconds(2)))
            {
                info.Resolution = "576p";
                if (info.Width == 0)
                {
                    info.Width = 720;
                }

                if (info.Height == 0)
                {
                    info.Height = 576;
                }
            }
            else if (Regex.IsMatch(normalized, @"\b(480P|480I|NTSC|SD)\b", RegexOptions.None, TimeSpan.FromSeconds(2)))
            {
                info.Resolution = "480p";
                if (info.Width == 0)
                {
                    info.Width = 854;
                }

                if (info.Height == 0)
                {
                    info.Height = 480;
                }
            }
        }
        else if (info.Width == 0 && info.Height == 0)
        {
            if (info.Resolution.Contains("2160p", StringComparison.OrdinalIgnoreCase) || info.Resolution.Contains("4K", StringComparison.OrdinalIgnoreCase) || Regex.IsMatch(normalized, @"\b(2160P|4K|UHD)\b", RegexOptions.None, TimeSpan.FromSeconds(2)))
            {
                info.Width = 3840;
                info.Height = 2160;
            }
            else if (info.Resolution.Contains("1080p", StringComparison.OrdinalIgnoreCase) || Regex.IsMatch(normalized, @"\b(1080P|1080I|FHD)\b", RegexOptions.None, TimeSpan.FromSeconds(2)))
            {
                info.Width = 1920;
                info.Height = 1080;
            }
            else if (info.Resolution.Contains("720p", StringComparison.OrdinalIgnoreCase) || Regex.IsMatch(normalized, @"\b720P\b|(?<!\b(DTS|TRUE)\s+)\bHD\b", RegexOptions.None, TimeSpan.FromSeconds(2)))
            {
                info.Width = 1280;
                info.Height = 720;
            }
            else if (info.Resolution.Contains("576p", StringComparison.OrdinalIgnoreCase) || Regex.IsMatch(normalized, @"\b(576P|576I|PAL)\b", RegexOptions.None, TimeSpan.FromSeconds(2)))
            {
                info.Width = 720;
                info.Height = 576;
            }
            else if (info.Resolution.Contains("480p", StringComparison.OrdinalIgnoreCase) || Regex.IsMatch(normalized, @"\b(480P|480I|NTSC|SD)\b", RegexOptions.None, TimeSpan.FromSeconds(2)))
            {
                info.Width = 854;
                info.Height = 480;
            }
        }

        // HDR (support hybrid / dual-layer HDR profiles without discarding base format)
        var hasDv = Regex.IsMatch(normalized, @"\b(DV|DOVI)\b|\bDOLBY\s*VISION\b", RegexOptions.None, TimeSpan.FromSeconds(2));
        var hasHdr10Plus = Regex.IsMatch(upper, @"\bHDR10\+", RegexOptions.None, TimeSpan.FromSeconds(2)) || Regex.IsMatch(normalized, @"\bHDR10\s*PLUS\b", RegexOptions.None, TimeSpan.FromSeconds(2));
        var hasHdr10 = Regex.IsMatch(normalized, @"\bHDR10\b", RegexOptions.None, TimeSpan.FromSeconds(2)) || (!hasHdr10Plus && Regex.IsMatch(normalized, @"\bHDR\b", RegexOptions.None, TimeSpan.FromSeconds(2)));
        var hasHlg = Regex.IsMatch(normalized, @"\bHLG\b", RegexOptions.None, TimeSpan.FromSeconds(2));

        if (hasDv)
        {
            if (info.HdrFormat == "HDR10+" || hasHdr10Plus)
            {
                info.HdrFormat = "Dolby Vision / HDR10+";
            }
            else if (info.HdrFormat == "HDR10" || hasHdr10)
            {
                info.HdrFormat = "Dolby Vision / HDR10";
            }
            else if (info.HdrFormat == "HLG" || hasHlg)
            {
                info.HdrFormat = "Dolby Vision / HLG";
            }
            else if (string.IsNullOrEmpty(info.HdrFormat) || info.HdrFormat == "SDR")
            {
                info.HdrFormat = "Dolby Vision";
            }
        }
        else if (info.HdrFormat == "Dolby Vision")
        {
            if (hasHdr10Plus)
            {
                info.HdrFormat = "Dolby Vision / HDR10+";
            }
            else if (hasHdr10)
            {
                info.HdrFormat = "Dolby Vision / HDR10";
            }
            else if (hasHlg)
            {
                info.HdrFormat = "Dolby Vision / HLG";
            }
        }
        else if (string.IsNullOrEmpty(info.HdrFormat) || info.HdrFormat == "SDR")
        {
            if (hasHdr10Plus)
            {
                info.HdrFormat = "HDR10+";
            }
            else if (hasHdr10)
            {
                info.HdrFormat = "HDR10";
            }
            else if (hasHlg)
            {
                info.HdrFormat = "HLG";
            }
        }

        // Video Codec (only if missing)
        if (string.IsNullOrEmpty(info.VideoCodec))
        {
            if (Regex.IsMatch(normalized, @"\b(HEVC|H\s*265|X265)\b", RegexOptions.None, TimeSpan.FromSeconds(2)))
            {
                info.VideoCodec = "HEVC / H.265";
            }
            else if (Regex.IsMatch(normalized, @"\b(AVC|H\s*264|X264)\b", RegexOptions.None, TimeSpan.FromSeconds(2)))
            {
                info.VideoCodec = "AVC / H.264";
            }
            else if (Regex.IsMatch(normalized, @"\bAV1\b", RegexOptions.None, TimeSpan.FromSeconds(2)))
            {
                info.VideoCodec = "AV1";
            }
            else if (Regex.IsMatch(normalized, @"\bVP9\b", RegexOptions.None, TimeSpan.FromSeconds(2)))
            {
                info.VideoCodec = "VP9";
            }
            else if (Regex.IsMatch(normalized, @"\bVP8\b", RegexOptions.None, TimeSpan.FromSeconds(2)))
            {
                info.VideoCodec = "VP8";
            }
            else if (Regex.IsMatch(normalized, @"\b(MPEG\s*2|MPEG2)\b", RegexOptions.None, TimeSpan.FromSeconds(2)))
            {
                info.VideoCodec = "MPEG-2";
            }
            else if (Regex.IsMatch(normalized, @"\b(VC\s*1|VC1|WVC1)\b", RegexOptions.None, TimeSpan.FromSeconds(2)))
            {
                info.VideoCodec = "VC-1";
            }
        }

        // Promote E-AC3 / DD+ to Dolby Atmos if filename hints include ATMOS or JOC (Joint Object Coding)
        if (!string.IsNullOrEmpty(info.AudioCodec) &&
            (info.AudioCodec.Contains("E-AC3", StringComparison.OrdinalIgnoreCase) ||
            info.AudioCodec.Contains("DD+", StringComparison.OrdinalIgnoreCase) ||
            info.AudioCodec.Contains("Dolby Digital Plus", StringComparison.OrdinalIgnoreCase)) &&
            Regex.IsMatch(normalized, @"\b(ATMOS|JOC)\b", RegexOptions.None, TimeSpan.FromSeconds(2)))
        {
            info.AudioCodec = "Dolby Atmos";
        }

        if (string.Equals(info.AudioCodec, "Dolby TrueHD", StringComparison.OrdinalIgnoreCase) &&
            Regex.IsMatch(normalized, @"\b(ATMOS|JOC)\b", RegexOptions.None, TimeSpan.FromSeconds(2)))
        {
            info.AudioCodec = "Dolby TrueHD / Atmos";
        }

        // Audio Codec & Channels (only if missing)
        if (string.IsNullOrEmpty(info.AudioCodec) || string.IsNullOrEmpty(info.AudioChannels))
        {
            string hintedCodec = null;
            string hintedChannels = null;

            if (Regex.IsMatch(normalized, @"\b(7\s*1|8CH)\b", RegexOptions.None, TimeSpan.FromSeconds(2)) || upper.Contains("7.1"))
            {
                hintedChannels = "7.1";
            }
            else if (Regex.IsMatch(normalized, @"\b(5\s*1|6CH|DD5\s*1)\b", RegexOptions.None, TimeSpan.FromSeconds(2)) || upper.Contains("5.1") || upper.Contains("DD5.1"))
            {
                hintedChannels = "5.1";
            }
            else if (Regex.IsMatch(normalized, @"\b(2\s*0|2CH|STEREO)\b", RegexOptions.None, TimeSpan.FromSeconds(2)) || upper.Contains("2.0"))
            {
                hintedChannels = "2.0";
            }
            else if (Regex.IsMatch(normalized, @"\b(1\s*0|1CH|MONO)\b", RegexOptions.None, TimeSpan.FromSeconds(2)) || upper.Contains("1.0"))
            {
                hintedChannels = "1.0";
            }

            if (Regex.IsMatch(normalized, @"\b(ATMOS|JOC)\b", RegexOptions.None, TimeSpan.FromSeconds(2)))
            {
                hintedCodec = "Dolby Atmos";
            }
            else if (Regex.IsMatch(normalized, @"\bTRUEHD\b", RegexOptions.None, TimeSpan.FromSeconds(2)))
            {
                hintedCodec = "Dolby TrueHD";
            }
            else if (Regex.IsMatch(normalized, @"\bDTS\s*HD(\s*MA)?\b", RegexOptions.None, TimeSpan.FromSeconds(2)))
            {
                hintedCodec = "DTS-HD MA";
            }
            else if (Regex.IsMatch(normalized, @"\bDTS\b", RegexOptions.None, TimeSpan.FromSeconds(2)))
            {
                hintedCodec = "DTS";
            }
            else if (Regex.IsMatch(normalized, @"\b(EAC3|DDP)\b", RegexOptions.None, TimeSpan.FromSeconds(2)) || upper.Contains("DD+"))
            {
                hintedCodec = "E-AC3 / DD+";
            }
            else if (Regex.IsMatch(normalized, @"\b(AC3|DD\s*5\s*1)\b", RegexOptions.None, TimeSpan.FromSeconds(2)) || upper.Contains("DD5.1") || upper.Contains("DD 5.1"))
            {
                hintedCodec = "AC3 / Dolby Digital";
            }
            else if (Regex.IsMatch(normalized, @"\bFLAC\b", RegexOptions.None, TimeSpan.FromSeconds(2)))
            {
                hintedCodec = "FLAC";
            }
            else if (Regex.IsMatch(normalized, @"\bAAC\b", RegexOptions.None, TimeSpan.FromSeconds(2)))
            {
                hintedCodec = "AAC";
            }
            else if (Regex.IsMatch(normalized, @"\bOPUS\b", RegexOptions.None, TimeSpan.FromSeconds(2)))
            {
                hintedCodec = "Opus";
            }
            else if (Regex.IsMatch(normalized, @"\bMP3\b", RegexOptions.None, TimeSpan.FromSeconds(2)))
            {
                hintedCodec = "MP3";
            }

            if (!string.IsNullOrEmpty(hintedCodec) && string.IsNullOrEmpty(info.AudioCodec))
            {
                info.AudioCodec = hintedCodec;
            }
            else if (string.Equals(info.AudioCodec, "Dolby TrueHD", StringComparison.OrdinalIgnoreCase) &&
                    Regex.IsMatch(normalized, @"\b(ATMOS|JOC)\b", RegexOptions.None, TimeSpan.FromSeconds(2)))
            {
                info.AudioCodec = "Dolby TrueHD / Atmos";
            }

            if (!string.IsNullOrEmpty(hintedChannels) && string.IsNullOrEmpty(info.AudioChannels))
            {
                info.AudioChannels = hintedChannels;
            }
        }
    }

    internal static byte[] UnescapeNalUnit(byte[] data, int offset, int length)
    {
        if (data == null || length <= 0 || offset + length > data.Length)
        {
            return Array.Empty<byte>();
        }

        var unescaped = new List<byte>(length);
        var end = offset + length;
        var i = offset;
        while (i < end)
        {
            if (i + 2 < end && data[i] == 0x00 && data[i + 1] == 0x00 && data[i + 2] == 0x03)
            {
                unescaped.Add(0x00);
                unescaped.Add(0x00);
                i += 3;
            }
            else
            {
                unescaped.Add(data[i]);
                i++;
            }
        }

        return unescaped.ToArray();
    }

    internal static bool ContainsHdr10PlusSei(byte[] nalPayload, int offset, int length)
    {
        if (nalPayload == null || length < 4 || offset + length > nalPayload.Length)
        {
            return false;
        }

        var pos = offset;
        var end = offset + length;

        while (pos < end)
        {
            var payloadType = 0;
            while (pos < end && nalPayload[pos] == 0xFF)
            {
                payloadType += 255;
                pos++;
            }

            if (pos >= end)
            {
                break;
            }

            payloadType += nalPayload[pos++];

            var payloadSize = 0;
            while (pos < end && nalPayload[pos] == 0xFF)
            {
                payloadSize += 255;
                pos++;
            }

            if (pos >= end)
            {
                break;
            }

            payloadSize += nalPayload[pos++];

            var effectiveSize = Math.Min(payloadSize, end - pos);

            // payloadType 4: user_data_registered_itu_t_t35 (SMPTE ST 2094-40 / HDR10+)
            if (payloadType == 4 && effectiveSize >= 3)
            {
                var countryCode = nalPayload[pos];
                if (countryCode == 0xB5)
                {
                    var providerCode = (ushort)((nalPayload[pos + 1] << 8) | nalPayload[pos + 2]);
                    if (providerCode == 0x003C)
                    {
                        return true;
                    }
                }
            }

            pos += payloadSize;
        }

        return false;
    }

    internal static bool ParseHvcCForHdr10Plus(byte[] hvcCData, int offset, int length)
    {
        if (hvcCData == null || length < 23 || offset + length > hvcCData.Length)
        {
            return false;
        }

        var pos = offset + 22;
        int numOfArrays = hvcCData[pos++];

        for (var i = 0; i < numOfArrays && pos + 3 <= offset + length; i++)
        {
            var arrayInfo = hvcCData[pos++];
            var nalUnitType = arrayInfo & 0x3F;
            var numNalus = (hvcCData[pos] << 8) | hvcCData[pos + 1];
            pos += 2;

            for (var j = 0; j < numNalus && pos + 2 <= offset + length; j++)
            {
                var nalLength = (hvcCData[pos] << 8) | hvcCData[pos + 1];
                pos += 2;

                if (nalLength <= 0 || pos + nalLength > offset + length)
                {
                    break;
                }

                if (nalUnitType == 39 || nalUnitType == 40)
                {
                    var unescaped = UnescapeNalUnit(hvcCData, pos, nalLength);
                    if (unescaped.Length > 2 && ContainsHdr10PlusSei(unescaped, 2, unescaped.Length - 2))
                    {
                        return true;
                    }
                }
                else if (nalLength > 2)
                {
                    var nType = (hvcCData[pos] >> 1) & 0x3F;
                    if (nType == 39 || nType == 40)
                    {
                        var unescaped = UnescapeNalUnit(hvcCData, pos, nalLength);
                        if (unescaped.Length > 2 && ContainsHdr10PlusSei(unescaped, 2, unescaped.Length - 2))
                        {
                            return true;
                        }
                    }
                }

                pos += nalLength;
            }
        }

        return false;
    }

    internal static bool ScanBufferForHdr10PlusSei(byte[] data, int offset, int length)
    {
        if (data == null || length < 8 || offset + length > data.Length)
        {
            return false;
        }

        var end = offset + length;

        var i = offset;
        while (i + 4 < end)
        {
            var startCodeLen = 0;
            if (data[i] == 0x00 && data[i + 1] == 0x00 && data[i + 2] == 0x01)
            {
                startCodeLen = 3;
            }
            else if (data[i] == 0x00 && data[i + 1] == 0x00 && data[i + 2] == 0x00 && data[i + 3] == 0x01)
            {
                startCodeLen = 4;
            }

            if (startCodeLen > 0)
            {
                var nalStart = i + startCodeLen;
                if (nalStart < end)
                {
                    var nalType = (data[nalStart] >> 1) & 0x3F;
                    if (nalType == 39 || nalType == 40)
                    {
                        var nalEnd = end;
                        for (var k = nalStart + 2; k + 2 < end; k++)
                        {
                            if (data[k] == 0x00 && data[k + 1] == 0x00 && (data[k + 2] == 0x01 || (k + 3 < end && data[k + 2] == 0x00 && data[k + 3] == 0x01)))
                            {
                                nalEnd = k;
                                break;
                            }
                        }

                        var nalLen = nalEnd - nalStart;
                        if (nalLen > 2)
                        {
                            var unescaped = UnescapeNalUnit(data, nalStart, nalLen);
                            if (unescaped.Length > 2 && ContainsHdr10PlusSei(unescaped, 2, unescaped.Length - 2))
                            {
                                return true;
                            }
                        }

                        i = nalEnd - 1;
                    }
                    else
                    {
                        var avcNalType = data[nalStart] & 0x1F;
                        if (avcNalType == 6)
                        {
                            var nalEnd = end;
                            for (var k = nalStart + 1; k + 2 < end; k++)
                            {
                                if (data[k] == 0x00 && data[k + 1] == 0x00 && (data[k + 2] == 0x01 || (k + 3 < end && data[k + 2] == 0x00 && data[k + 3] == 0x01)))
                                {
                                    nalEnd = k;
                                    break;
                                }
                            }

                            var nalLen = nalEnd - nalStart;
                            if (nalLen > 1)
                            {
                                var unescaped = UnescapeNalUnit(data, nalStart, nalLen);
                                if (unescaped.Length > 1 && ContainsHdr10PlusSei(unescaped, 1, unescaped.Length - 1))
                                {
                                    return true;
                                }
                            }

                            i = nalEnd - 1;
                        }
                    }
                }
            }

            i++;
        }

        return false;
    }

    private sealed class NonExclusiveFileAbstraction : TagLib.File.IFileAbstraction, IDisposable
    {
        private readonly string filePath;
        private Stream readStream;

        public NonExclusiveFileAbstraction(string filePath)
        {
            this.filePath = filePath;
        }

        public string Name => this.filePath;

        public Stream ReadStream => this.readStream ??= new FileStream(this.filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

        public Stream WriteStream => throw new NotSupportedException("TagLib inspection does not perform write operations.");

        public void CloseStream(Stream stream)
        {
            if (stream != null)
            {
                stream.Dispose();
                if (ReferenceEquals(this.readStream, stream))
                {
                    this.readStream = null;
                }
            }
        }

        public void Dispose()
        {
            this.readStream?.Dispose();
            this.readStream = null;
        }
    }
}
