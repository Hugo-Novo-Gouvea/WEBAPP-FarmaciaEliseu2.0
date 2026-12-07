using System.Globalization;
using System.Text;

namespace FarmaciaEliseu.Api.Services;

public static class BuscaTexto
{
    public const string Acentuados =
        "ÁÀÂÃÄÉÈÊËÍÌÎÏÓÒÔÕÖÚÙÛÜÇÑáàâãäéèêëíìîïóòôõöúùûüçñ'´’‘`";

    public const string SemAcento =
        "AAAAAEEEEIIIIOOOOOUUUUCNaaaaaeeeeiiiiooooouuuucn";

    private static readonly char[] Apostrofos = ['\'', '´', '’', '‘', '`'];

    public static string Normalizar(string texto)
    {
        var semApostrofo = string.Concat(texto.Where(c => !Apostrofos.Contains(c)));
        var decomposto = semApostrofo.Normalize(NormalizationForm.FormD);
        var resultado = new StringBuilder(decomposto.Length);
        foreach (var c in decomposto)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            {
                resultado.Append(c);
            }
        }
        return resultado.ToString().Normalize(NormalizationForm.FormC);
    }

    public static string[] Palavras(string texto) =>
        Normalizar(texto).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
