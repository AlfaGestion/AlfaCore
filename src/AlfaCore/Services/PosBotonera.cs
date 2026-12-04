namespace AlfaCore.Services;

/// <summary>Un botón guardado de un grupo. <paramref name="Posicion"/> null = quitado a propósito.</summary>
/// <param name="Agregado">Puesto a mano: se muestra aunque el código no pertenezca al grupo.</param>
public sealed record PosBoton(string Codigo, int? Posicion, bool Agregado);

/// <summary>
/// Reglas de la distribución gráfica de la botonera táctil. Una grilla es una lista de posiciones donde
/// null es un lugar libre. La "base" son los códigos que el grupo tendría sin personalizar (rubros del punto
/// de venta, artículos del rubro o lista Top); lo guardado solo decide dónde va cada uno.
/// </summary>
public static class PosBotonera
{
    public const string GrupoRubros = "@RUBROS@";
    public const string GrupoTop = "@TOP@";
    /// <summary>Lista Top propia del punto de venta (la distribución sobre la lista general usa "@TOP@").</summary>
    public const string GrupoTopPropio = "@TOPPV@";
    /// <summary>Tope de posiciones de una grilla.</summary>
    public const int MaximoPosiciones = 600;

    private static readonly StringComparer Comparador = StringComparer.OrdinalIgnoreCase;

    /// <summary>
    /// Grilla a mostrar. Lo que sigue en el grupo conserva su lugar; lo nuevo ocupa los lugares que dejaron
    /// los códigos que salieron del grupo y, si no alcanzan, va al final. Los huecos dejados a mano se respetan.
    /// </summary>
    public static List<string?> Armar(IReadOnlyList<string> baseGrupo, IReadOnlyList<PosBoton>? guardado)
    {
        var codigos = Limpiar(baseGrupo);
        if (guardado is null || guardado.Count == 0)
            return codigos.Select(x => (string?)x).ToList();

        var enBase = codigos.ToHashSet(Comparador);
        var conocidos = guardado.Select(x => x.Codigo.Trim()).ToHashSet(Comparador);
        var grilla = new List<string?>();
        var liberados = new SortedSet<int>();
        foreach (var boton in guardado.Where(x => x.Posicion is >= 0 and < MaximoPosiciones).OrderBy(x => x.Posicion))
        {
            var posicion = boton.Posicion!.Value;
            var codigo = boton.Codigo.Trim();
            Completar(grilla, posicion);
            if (!boton.Agregado && !enBase.Contains(codigo))
                liberados.Add(posicion);
            else if (grilla[posicion] is null)
                grilla[posicion] = codigo;
        }

        foreach (var nuevo in codigos.Where(x => !conocidos.Contains(x)))
        {
            var libre = liberados.FirstOrDefault(i => grilla[i] is null, -1);
            if (libre >= 0)
                grilla[libre] = nuevo;
            else
                grilla.Add(nuevo);
        }
        return Recortar(grilla);
    }

    /// <summary>Mueve un botón: si el destino está ocupado se intercambian; si está libre se traslada.</summary>
    public static List<string?> Mover(IReadOnlyList<string?> grilla, int desde, int hasta)
    {
        var nueva = grilla.ToList();
        if (desde < 0 || desde >= nueva.Count || nueva[desde] is null || hasta < 0 || hasta >= MaximoPosiciones || desde == hasta)
            return nueva;
        Completar(nueva, hasta);
        (nueva[desde], nueva[hasta]) = (nueva[hasta], nueva[desde]);
        return Recortar(nueva);
    }

    /// <summary>Pone un código en la posición. Si ya estaba en otra, intercambia (nunca queda duplicado).</summary>
    public static List<string?> Reemplazar(IReadOnlyList<string?> grilla, int posicion, string codigo)
    {
        var nueva = grilla.ToList();
        var limpio = (codigo ?? string.Empty).Trim();
        if (limpio.Length == 0 || posicion < 0 || posicion >= MaximoPosiciones)
            return nueva;
        Completar(nueva, posicion);
        var actual = nueva.FindIndex(x => Comparador.Equals(x, limpio));
        if (actual >= 0)
            return Mover(nueva, actual, posicion);
        nueva[posicion] = limpio;
        return nueva;
    }

    public static List<string?> Quitar(IReadOnlyList<string?> grilla, int posicion)
    {
        var nueva = grilla.ToList();
        if (posicion >= 0 && posicion < nueva.Count)
            nueva[posicion] = null;
        return Recortar(nueva);
    }

    /// <summary>
    /// Suma sugerencias (ya elegidas por orden de preferencia) en los lugares libres y después al final, sin
    /// mover los botones que están y sin pasar la capacidad.
    /// </summary>
    public static List<string?> Sugerir(IReadOnlyList<string?> grilla, IReadOnlyList<string> sugeridos, int capacidad)
    {
        var nueva = grilla.ToList();
        var presentes = nueva.Where(x => x is not null).Select(x => x!.Trim()).ToHashSet(Comparador);
        var cupo = Math.Min(capacidad, MaximoPosiciones) - presentes.Count;
        foreach (var codigo in Limpiar(sugeridos).Where(x => !presentes.Contains(x)))
        {
            if (cupo <= 0)
                break;
            var libre = nueva.IndexOf(null);
            if (libre >= 0)
                nueva[libre] = codigo;
            else
                nueva.Add(codigo);
            cupo--;
        }
        return Recortar(nueva);
    }

    /// <summary>Filas a guardar: cada botón con su posición y los de la base que no están, como quitados.</summary>
    public static List<PosBoton> AFilas(IReadOnlyList<string?> grilla, IReadOnlyList<string> baseGrupo)
    {
        var codigos = Limpiar(baseGrupo);
        var enBase = codigos.ToHashSet(Comparador);
        var usados = new HashSet<string>(Comparador);
        var filas = new List<PosBoton>();
        for (var i = 0; i < grilla.Count && i < MaximoPosiciones; i++)
        {
            var codigo = grilla[i]?.Trim();
            if (!string.IsNullOrEmpty(codigo) && usados.Add(codigo))
                filas.Add(new PosBoton(codigo, i, !enBase.Contains(codigo)));
        }
        filas.AddRange(codigos.Where(x => !usados.Contains(x)).Select(x => new PosBoton(x, null, false)));
        return filas;
    }

    private static List<string> Limpiar(IReadOnlyList<string> codigos)
        => codigos.Select(x => (x ?? string.Empty).Trim()).Where(x => x.Length > 0).Distinct(Comparador).ToList();

    private static void Completar(List<string?> grilla, int posicion)
    {
        while (grilla.Count <= posicion)
            grilla.Add(null);
    }

    private static List<string?> Recortar(List<string?> grilla)
    {
        while (grilla.Count > 0 && grilla[^1] is null)
            grilla.RemoveAt(grilla.Count - 1);
        return grilla;
    }
}
