using System.Text;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using Vora.Application.Comics.Text;
using Vora.Domain.Entities.Comics;

namespace Vora.Infrastructure.Comics;

public sealed class OnnxComicLetterReader : IComicLetterReader, IDisposable
{
    private const int LongestSide = 1920;
    private const int SideStep = 32;
    private const int LineHeight = 48;
    private const int ShortestLine = 32;
    private const int LongestLine = 2400;
    private const int Cores = 4;

    private static readonly float[] Mean = [0.406f, 0.456f, 0.485f];
    private static readonly float[] Spread = [0.225f, 0.224f, 0.229f];
    private static readonly DecoderOptions FirstFrame = new() { MaxFrames = 1 };

    private readonly Lock _gate = new();
    private readonly Dictionary<int, Models> _models = [];

    public Task<IReadOnlyList<ComicTextLine>> ReadAsync(byte[] picture, ComicTextModelFiles models, bool gently = false, CancellationToken cancellationToken = default) =>
        Task.Run<IReadOnlyList<ComicTextLine>>(() => Read(picture, Opened(models, gently), cancellationToken), cancellationToken);

    public void Dispose()
    {
        foreach (var models in _models.Values) models.Dispose();
        _models.Clear();
    }

    private Models Opened(ComicTextModelFiles files, bool gently)
    {
        var cores = gently ? Math.Clamp(Environment.ProcessorCount / 2, 1, Cores) : Math.Min(Cores, Environment.ProcessorCount);
        lock (_gate)
        {
            if (_models.TryGetValue(cores, out var known) && known.Files == files) return known;
            _models.Remove(cores);
            known?.Dispose();
            return _models[cores] = new Models(files, cores);
        }
    }

    private static List<ComicTextLine> Read(byte[] picture, Models models, CancellationToken cancellationToken)
    {
        using var page = Image.Load<Rgb24>(FirstFrame, picture);
        var lines = new List<ComicTextLine>();
        foreach (var spot in Find(page, models))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (text, sureness) = Spell(page, spot, models);
            if (text.Length == 0) continue;
            lines.Add(new ComicTextLine(
                new ComicPanel((double)spot.Left / page.Width, (double)spot.Top / page.Height, (double)spot.Width / page.Width, (double)spot.Height / page.Height), text, sureness));
        }
        return lines;
    }

    private static List<Rectangle> Find(Image<Rgb24> page, Models models)
    {
        var scale = (double)LongestSide / Math.Max(page.Width, page.Height);
        int width = Step(page.Width * scale), height = Step(page.Height * scale);
        using var small = page.Clone(picture => picture.Resize(width, height));
        using var answer = models.Finder.Run([NamedOnnxValue.CreateFromTensor(models.Finder.InputNames[0], Pixels(small, Mean, Spread))]);
        var chances = answer[0].AsTensor<float>().ToDenseTensor();
        int w = chances.Dimensions[3], h = chances.Dimensions[2];
        double across = (double)page.Width / w, down = (double)page.Height / h;
        return LetterSpots.In(chances.Buffer.Span, w, h)
            .Select(spot => Rectangle.Intersect(
                Rectangle.FromLTRB((int)(spot.Left * across), (int)(spot.Top * down), (int)Math.Ceiling(spot.Right * across), (int)Math.Ceiling(spot.Bottom * down)), page.Bounds))
            .Where(spot => spot is { Width: > 2, Height: > 2 })
            .ToList();

        static int Step(double side) => Math.Max(SideStep, (int)Math.Round(side / SideStep) * SideStep);
    }

    private static (string Text, double Sureness) Spell(Image<Rgb24> page, Rectangle spot, Models models)
    {
        var width = Math.Clamp((int)Math.Ceiling((double)spot.Width * LineHeight / spot.Height), ShortestLine, LongestLine);
        using var line = page.Clone(picture => picture.Crop(spot).Resize(width, LineHeight));
        float[] half = [0.5f, 0.5f, 0.5f];
        using var answer = models.Reader.Run([NamedOnnxValue.CreateFromTensor(models.Reader.InputNames[0], Pixels(line, half, half))]);
        var chances = answer[0].AsTensor<float>().ToDenseTensor();
        int steps = chances.Dimensions[1], letters = chances.Dimensions[2];
        var span = chances.Buffer.Span;
        var text = new StringBuilder();
        double sum = 0;
        int kept = 0, before = 0;
        for (var step = 0; step < steps; step++)
        {
            var row = span.Slice(step * letters, letters);
            var best = 0;
            for (var i = 1; i < letters; i++)
            {
                if (row[i] > row[best]) best = i;
            }
            if (best != 0 && best != before && best < models.Letters.Length)
            {
                text.Append(models.Letters[best]);
                sum += row[best];
                kept++;
            }
            before = best;
        }
        return kept == 0 ? ("", 0) : (text.ToString().Trim(), sum / kept);
    }

    private static DenseTensor<float> Pixels(Image<Rgb24> image, float[] mean, float[] spread)
    {
        int width = image.Width, size = width * image.Height;
        var tensor = new DenseTensor<float>([1, 3, image.Height, width]);
        image.ProcessPixelRows(rows =>
        {
            var values = tensor.Buffer.Span;
            for (var y = 0; y < rows.Height; y++)
            {
                var row = rows.GetRowSpan(y);
                for (var x = 0; x < row.Length; x++)
                {
                    var at = y * width + x;
                    values[at] = (row[x].B / 255f - mean[0]) / spread[0];
                    values[size + at] = (row[x].G / 255f - mean[1]) / spread[1];
                    values[2 * size + at] = (row[x].R / 255f - mean[2]) / spread[2];
                }
            }
        });
        return tensor;
    }

    private sealed class Models : IDisposable
    {
        public Models(ComicTextModelFiles files, int cores)
        {
            Files = files;
            Letters = LetterList.Read(File.ReadLines(files.Letters));
            using var options = new SessionOptions { IntraOpNumThreads = cores, LogSeverityLevel = OrtLoggingLevel.ORT_LOGGING_LEVEL_ERROR };
            Finder = new InferenceSession(files.Finder, options);
            Reader = new InferenceSession(files.Reader, options);
        }

        public ComicTextModelFiles Files { get; }
        public string[] Letters { get; }
        public InferenceSession Finder { get; }
        public InferenceSession Reader { get; }

        public void Dispose()
        {
            Finder.Dispose();
            Reader.Dispose();
        }
    }
}
