using System.Globalization;

namespace AlfaCore.Common;

/// <summary>
/// Interpreta importes y cantidades leídos de documentos (IA, OCR, planillas) sin saber de antemano si vienen con formato
/// argentino ("25.490,00") o anglosajón ("25,490.00"). Regla: si aparecen punto y coma, el último que aparece es el decimal;
/// si un solo separador se repite ("1.234.567"), es de miles; si aparece una sola vez, es el decimal.
/// </summary>
public static class NumeroLeido
{
    public static decimal? Parse(string? texto)
    {
        if(string.IsNullOrWhiteSpace(texto))return null;
        var t=new string(texto.Where(c=>!char.IsWhiteSpace(c)&&c is not ('$' or '%')).ToArray());
        var negativo=false;
        if(t.StartsWith('(')&&t.EndsWith(')')){negativo=true;t=t[1..^1];}
        if(t.EndsWith('-')){negativo=true;t=t[..^1];}
        var punto=t.LastIndexOf('.');var coma=t.LastIndexOf(',');
        if(punto>=0&&coma>=0)
            t=punto>coma?t.Replace(",",string.Empty):t.Replace(".",string.Empty).Replace(',','.');
        else if(coma>=0)
            t=t.Count(c=>c==',')>1?t.Replace(",",string.Empty):t.Replace(',','.');
        else if(punto>=0&&t.Count(c=>c=='.')>1)
            t=t.Replace(".",string.Empty);
        if(!decimal.TryParse(t,NumberStyles.AllowLeadingSign|NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var n))return null;
        return negativo?-Math.Abs(n):n;
    }
}
