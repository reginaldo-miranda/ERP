using System.Text;

namespace ERP.Application.Fiscal.Common;

/// <summary>
/// Gerador leve e sem dependências externas de código de barras Code 128 (Set C para dígitos pares como chave NF-e de 44 dígitos, Set B para texto geral) em formato SVG.
/// </summary>
public static class Code128SvgGenerator
{
    private const int StartB = 104;
    private const int StartC = 105;
    private const int Stop = 106;
    private const int QuietZoneModules = 10;

    // Padrões oficiais ISO/IEC 15417 (larguras alternadas barra/espaço) para símbolos 0..106.
    private static readonly int[][] Patterns =
    [
        [2,1,2,2,2,2], [2,2,2,1,2,2], [2,2,2,2,2,1], [1,2,1,2,2,3], [1,2,1,3,2,2],
        [1,3,1,2,2,2], [1,2,2,2,1,3], [1,2,2,3,1,2], [1,3,2,2,1,2], [2,2,1,2,1,3],
        [2,2,1,3,1,2], [2,3,1,2,1,2], [1,1,2,2,3,2], [1,2,2,1,3,2], [1,2,2,2,3,1],
        [1,1,3,2,2,2], [1,2,3,1,2,2], [1,2,3,2,2,1], [2,2,3,2,1,1], [2,2,1,1,3,2],
        [2,2,1,2,3,1], [2,1,3,2,1,2], [2,2,3,1,1,2], [3,1,2,1,3,1], [3,1,1,2,2,2],
        [3,2,1,1,2,2], [3,2,1,2,2,1], [3,1,2,2,1,2], [3,2,2,1,1,2], [3,2,2,2,1,1],
        [2,1,2,1,2,3], [2,1,2,3,2,1], [2,3,2,1,2,1], [1,1,1,3,2,3], [1,3,1,1,2,3],
        [1,3,1,3,2,1], [1,1,2,3,1,3], [1,3,2,1,1,3], [1,3,2,3,1,1], [2,1,1,3,1,3],
        [2,3,1,1,1,3], [2,3,1,3,1,1], [1,1,2,1,3,3], [1,1,2,3,3,1], [1,3,2,1,3,1],
        [1,1,3,1,2,3], [1,1,3,3,2,1], [1,3,3,1,2,1], [3,1,3,1,2,1], [2,1,1,3,3,1],
        [2,3,1,1,3,1], [2,1,3,1,1,3], [2,1,3,3,1,1], [2,1,3,1,3,1], [3,1,1,1,2,3],
        [3,1,1,3,2,1], [3,3,1,1,2,1], [3,1,2,1,1,3], [3,1,2,3,1,1], [3,3,2,1,1,1],
        [3,1,4,1,1,1], [2,2,1,4,1,1], [4,3,1,1,1,1], [1,1,1,2,2,4], [1,1,1,4,2,2],
        [1,2,1,1,2,4], [1,2,1,4,2,1], [1,4,1,1,2,2], [1,4,1,2,2,1], [1,1,2,2,1,4],
        [1,1,2,4,1,2], [1,2,2,1,1,4], [1,2,2,4,1,1], [1,4,2,1,1,2], [1,4,2,2,1,1],
        [2,4,1,2,1,1], [2,2,1,1,1,4], [4,1,3,1,1,1], [2,4,1,1,1,2], [1,3,4,1,1,1],
        [1,1,1,2,4,2], [1,2,1,1,4,2], [1,2,1,2,4,1], [1,1,4,2,1,2], [1,2,4,1,1,2],
        [1,2,4,2,1,1], [4,1,1,2,1,2], [4,2,1,1,1,2], [4,2,1,2,1,1], [2,1,2,1,4,1],
        [2,1,4,1,2,1], [4,1,2,1,2,1], [1,1,1,1,4,3], [1,1,1,3,4,1], [1,3,1,1,4,1],
        [1,1,4,1,1,3], [1,1,4,3,1,1], [4,1,1,1,1,3], [4,1,1,3,1,1], [1,1,3,1,4,1],
        [1,1,4,1,3,1], [3,1,1,1,4,1], [4,1,1,1,3,1], [2,1,1,4,1,2], [2,1,1,2,1,4],
        [2,1,1,2,3,2], [2,3,3,1,1,1,2]
    ];

    public static string GenerateSvg(string data, int moduleWidth = 2, int height = 60)
    {
        if (string.IsNullOrWhiteSpace(data))
            throw new ArgumentException("Dados para código de barras não podem ser vazios.", nameof(data));

        if (moduleWidth <= 0) moduleWidth = 1;
        if (height <= 0) height = 40;

        var trimmed = data.Trim();
        var codes = new List<int>();
        bool useSetC = trimmed.Length % 2 == 0 && trimmed.All(char.IsAsciiDigit);

        int startCode = useSetC ? StartC : StartB;
        codes.Add(startCode);

        if (useSetC)
        {
            for (int i = 0; i < trimmed.Length; i += 2)
            {
                int value = (trimmed[i] - '0') * 10 + (trimmed[i + 1] - '0');
                codes.Add(value);
            }
        }
        else
        {
            foreach (char ch in trimmed)
            {
                int code = ch - 32;
                if (code < 0 || code > 94)
                    code = '?' - 32;
                codes.Add(code);
            }
        }

        int checksum = startCode;
        for (int i = 1; i < codes.Count; i++)
        {
            checksum += codes[i] * i;
        }
        checksum %= 103;
        codes.Add(checksum);
        codes.Add(Stop);

        int totalModules = QuietZoneModules * 2;
        foreach (var c in codes)
        {
            foreach (var w in Patterns[c])
                totalModules += w;
        }

        int totalWidth = totalModules * moduleWidth;
        var sb = new StringBuilder();
        sb.Append($"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {totalWidth} {height}\" preserveAspectRatio=\"none\" shape-rendering=\"crispEdges\">");
        sb.Append($"<rect x=\"0\" y=\"0\" width=\"{totalWidth}\" height=\"{height}\" fill=\"#FFFFFF\"/>");

        int x = QuietZoneModules * moduleWidth;
        foreach (var c in codes)
        {
            var pattern = Patterns[c];
            for (int i = 0; i < pattern.Length; i++)
            {
                int barWidth = pattern[i] * moduleWidth;
                if (i % 2 == 0)
                {
                    sb.Append($"<rect x=\"{x}\" y=\"0\" width=\"{barWidth}\" height=\"{height}\" fill=\"#000000\"/>");
                }
                x += barWidth;
            }
        }

        sb.Append("</svg>");
        return sb.ToString();
    }
}
