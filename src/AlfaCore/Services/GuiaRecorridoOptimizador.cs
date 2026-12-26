using AlfaCore.Models;

namespace AlfaCore.Services;

/// <summary>
/// Calcula a qué hora llega el vehículo a cada parada y busca un buen orden de entrega. Es para un vehículo y sin servicios externos: los
/// tiempos de viaje se estiman con la distancia en línea recta, no con las calles ni el tránsito.
/// </summary>
public static class GuiaRecorridoOptimizador
{
    /// <summary>Cuánto más larga es la calle que la línea recta (en una cuadrícula ronda entre 1,2 y 1,4).</summary>
    public const double FactorCalle = 1.3;

    // ── Horarios ────────────────────────────────────────────────────────────────────────────────

    /// <summary>1 = lunes … 7 = domingo.</summary>
    public static int Dia(DateTime fecha) => fecha.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)fecha.DayOfWeek;

    /// <summary>08:30 → 510. Null si no es una hora.</summary>
    public static int? LeerHora(string? texto)
        => TimeOnly.TryParseExact((texto ?? "").Trim(), ["HH:mm", "H:mm", "HH:mm:ss"], out var h) ? h.Hour * 60 + h.Minute : null;
    /// <summary>510 → 08:30. Pasada la medianoche avisa que es del día siguiente.</summary>
    public static string Hora(int minutos) => $"{minutos / 60 % 24:00}:{minutos % 60:00}{(minutos >= 1440 ? " (+1)" : "")}";

    /// <summary>"Lun a Vie 08:00 a 12:00 y 16:00 a 20:00; Sáb 08:00 a 13:00".</summary>
    public static string Texto(IEnumerable<GuiaHorario> horarios)
    {
        string[] dias = ["", "Lun", "Mar", "Mié", "Jue", "Vie", "Sáb", "Dom"];
        var grupos = new List<(int Desde, int Hasta, string Horas)>();
        foreach (var g in horarios.GroupBy(h => h.Dia).OrderBy(g => g.Key))
        {
            var horas = string.Join(" y ", g.OrderBy(h => h.Desde).Select(h => $"{Hora(h.Desde)} a {Hora(h.Hasta)}"));
            if (grupos.Count > 0 && grupos[^1].Horas == horas && grupos[^1].Hasta == g.Key - 1) grupos[^1] = (grupos[^1].Desde, g.Key, horas);
            else grupos.Add((g.Key, g.Key, horas));
        }
        return string.Join("; ", grupos.Select(g => $"{dias[g.Desde]}{(g.Hasta > g.Desde ? $" a {dias[g.Hasta]}" : "")} {g.Horas}"));
    }

    /// <summary>Revisa los horarios de una parada; vacío si están bien.</summary>
    public static string Validar(IReadOnlyCollection<GuiaHorario> horarios)
    {
        if (horarios.Any(h => h.Dia is < 1 or > 7 || h.Desde < 0 || h.Hasta > 1440 || h.Desde >= h.Hasta)) return "En cada horario, «hasta» tiene que ser posterior a «desde».";
        return horarios.GroupBy(h => h.Dia).Any(g => { var o = g.OrderBy(h => h.Desde).ToList(); return o.Zip(o.Skip(1)).Any(p => p.Second.Desde <= p.First.Hasta); })
            ? "Los dos horarios de un mismo día se superponen." : "";
    }

    // ── Tiempos ─────────────────────────────────────────────────────────────────────────────────

    private static double Viaje(GuiaPunto a, GuiaPunto b, int velocidad) => GuiaRecorridoCalculo.Km(a, b) * FactorCalle / Math.Max(1, velocidad) * 60;

    /// <summary>Lo que necesita el cálculo de cada parada, ya resuelto para el día de la guía.</summary>
    private sealed record Nodo(GuiaPunto? Punto, int Minutos, bool Cerrado, (int Desde, int Hasta)[] Ventanas);
    private static Nodo ANodo(GuiaParada p, int dia, int minutosParada) => new(p.Punto, p.Minutos ?? minutosParada, p.Horarios.Count > 0 && p.Horarios.All(h => h.Dia != dia),
        p.Horarios.Where(h => h.Dia == dia).OrderBy(h => h.Desde).Select(h => (h.Desde, h.Hasta)).ToArray());

    /// <summary>Cuándo empieza a descargar si llega a <paramref name="llega"/>; Tarde son los minutos pasados del último horario del día.</summary>
    private static (double Inicio, double Tarde) Atender(Nodo n, double llega)
    {
        foreach (var (desde, hasta) in n.Ventanas) if (llega <= hasta) return (Math.Max(llega, desde), 0);
        return (llega, n.Ventanas.Length == 0 ? 0 : llega - n.Ventanas[^1].Hasta);
    }

    /// <summary>Hora estimada de cada parada en el orden dado. Una parada sin ubicar no tiene hora y las siguientes se cuentan desde la última ubicada.</summary>
    public static GuiaPlan Planificar(GuiaRecorrido r)
    {
        var dia = Dia(r.Guia.Fecha); var lugar = r.Salida.Punto; double t = r.Salida.Hora, km = 0;
        var llegadas = new List<GuiaLlegada>();
        foreach (var p in r.Paradas)
        {
            var n = ANodo(p, dia, r.MinutosParada);
            if (n.Punto is null || lugar is null)
            {
                llegadas.Add(new(null, 0, n.Cerrado, n.Cerrado ? "No recibe ese día" : ""));
                t += n.Minutos; if (n.Punto is not null) lugar = n.Punto;
                continue;
            }
            km += GuiaRecorridoCalculo.Km(lugar, n.Punto) * FactorCalle;
            t += Viaje(lugar, n.Punto, r.Velocidad); lugar = n.Punto;
            var (inicio, tarde) = Atender(n, t);
            llegadas.Add(new((int)Math.Round(t), (int)Math.Round(inicio - t), n.Cerrado || tarde > 0, n.Cerrado ? "No recibe ese día" : tarde > 0 ? $"Recibe hasta las {Hora(n.Ventanas[^1].Hasta)}" : ""));
            t = inicio + n.Minutos;
        }
        if (r.Salida is { Vuelve: true, Punto: { } s } && lugar is not null) { km += GuiaRecorridoCalculo.Km(lugar, s) * FactorCalle; t += Viaje(lugar, s, r.Velocidad); }
        return new(llegadas, (int)Math.Round(t), km);
    }

    // ── Orden ───────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Propone un orden: primero, la menor cantidad de paradas fuera de horario; después, terminar antes; después, menos kilómetros. Las
    /// paradas fijas conservan su posición y las que no están ubicadas quedan al final, en el orden que tenían.
    /// </summary>
    public static List<GuiaParada> Armar(GuiaRecorrido r, CancellationToken ct = default)
    {
        if (r.Salida.Punto is not { } salida) return [.. r.Paradas];
        var sinUbicar = r.Paradas.Where(p => p.Punto is null && !p.Fija).ToList();
        var total = r.Paradas.Count - sinUbicar.Count;
        var libres = r.Paradas.Where(p => p.Punto is not null && !p.Fija).ToList();
        // Los lugares fijos se respetan; si las sin ubicar dejaron el recorrido más corto que la posición fija, va al último lugar libre.
        var fijas = new GuiaParada?[total];
        foreach (var (p, i) in r.Paradas.Select((p, i) => (p, i)).Where(x => x.p.Fija).Reverse())
        {
            var lugar = Math.Min(i, total - 1); while (fijas[lugar] is not null) lugar--;
            fijas[lugar] = p;
        }

        var dia = Dia(r.Guia.Fecha);
        var paradas = libres.Concat(fijas.OfType<GuiaParada>()).ToList();
        var nodos = paradas.Select(p => ANodo(p, dia, r.MinutosParada)).ToArray();
        // Matriz de tiempos; el último índice es la salida. Una fija sin ubicar no suma viaje.
        var m = paradas.Count; var puntos = nodos.Select(n => n.Punto).Append(salida).ToArray(); var viaje = new double[m + 1, m + 1];
        for (var a = 0; a <= m; a++) for (var b = 0; b <= m; b++) viaje[a, b] = puntos[a] is { } x && puntos[b] is { } y ? Viaje(x, y, r.Velocidad) : 0;
        var indiceFijas = fijas.Select(p => p is null ? -1 : paradas.IndexOf(p)).ToArray();

        double Costo(int[] orden)
        {
            double t = r.Salida.Hora, enViaje = 0, tarde = 0; int fuera = 0, lugar = m, k = 0;
            for (var i = 0; i < total; i++)
            {
                var n = indiceFijas[i] >= 0 ? indiceFijas[i] : orden[k++];
                var v = viaje[lugar, n]; t += v; enViaje += v; if (nodos[n].Punto is not null) lugar = n;
                var (inicio, atraso) = Atender(nodos[n], t);
                if (atraso > 0) { fuera++; tarde += atraso; }
                t = inicio + nodos[n].Minutos;
            }
            if (r.Salida.Vuelve) { var v = viaje[lugar, m]; t += v; enViaje += v; }
            return fuera * 1e7 + tarde * 1e3 + (t - r.Salida.Hora) + enViaje * .5;
        }

        // Con muchas paradas se corta por tiempo y queda lo mejor encontrado.
        var limite = Environment.TickCount64 + 3000;
        int[] Mejorar(int[] orden)
        {
            var (mejor, costo) = (orden, Costo(orden));
            for (var cambio = true; cambio && Environment.TickCount64 < limite;)
            {
                cambio = false; ct.ThrowIfCancellationRequested();
                foreach (var otro in Vecinos(mejor))
                {
                    var c = Costo(otro);
                    if (c >= costo - 1e-6) continue;
                    (mejor, costo, cambio) = (otro, c, true); break;
                }
            }
            return mejor;
        }

        // Arranques: el orden actual, siempre la más cercana, y por hora de cierre.
        var actual = Enumerable.Range(0, libres.Count).ToArray();
        if (libres.Count > 1)
        {
            var cercanas = new List<int>(); var faltan = actual.ToHashSet(); var desde = m;
            while (faltan.Count > 0) { desde = faltan.MinBy(x => (viaje[desde, x], x)); cercanas.Add(desde); faltan.Remove(desde); }
            var cierre = actual.OrderBy(x => nodos[x].Ventanas.Length == 0 ? int.MaxValue : nodos[x].Ventanas[^1].Hasta).ThenBy(x => cercanas.IndexOf(x)).ToArray();
            var mejor = new[] { actual, cercanas.ToArray(), cierre }.Select(Mejorar).MinBy(Costo)!;
            // Sacudones para salir de un óptimo local; semilla fija para que el mismo reparto dé siempre lo mismo.
            var azar = new Random(1);
            for (var i = 0; i < 60 && libres.Count > 3 && Environment.TickCount64 < limite; i++)
            {
                var c = Enumerable.Range(0, 3).Select(_ => azar.Next(1, mejor.Length)).Order().ToArray();
                var otro = Mejorar([.. mejor[..c[0]], .. mejor[c[1]..c[2]], .. mejor[c[0]..c[1]], .. mejor[c[2]..]]);
                if (Costo(otro) < Costo(mejor) - 1e-6) mejor = otro;
            }
            actual = mejor;
        }

        var cola = new Queue<GuiaParada>(actual.Select(x => libres[x]));
        return [.. fijas.Select(p => p ?? cola.Dequeue()), .. sinUbicar];
    }

    /// <summary>Órdenes parecidos: mover tramos de 1 a 3 paradas (derechos o al revés) e invertir tramos.</summary>
    private static IEnumerable<int[]> Vecinos(int[] o)
    {
        for (var largo = 1; largo <= 3; largo++)
            for (var i = 0; i + largo <= o.Length; i++)
            {
                var tramo = o[i..(i + largo)]; int[] resto = [.. o[..i], .. o[(i + largo)..]];
                for (var j = 0; j <= resto.Length; j++)
                {
                    if (j != i) yield return [.. resto[..j], .. tramo, .. resto[j..]];
                    if (largo > 1) yield return [.. resto[..j], .. tramo.Reverse(), .. resto[j..]];
                }
            }
        for (var i = 0; i < o.Length - 1; i++)
            for (var j = i + 4; j <= o.Length; j++)
                yield return [.. o[..i], .. o[i..j].Reverse(), .. o[j..]];
    }
}
