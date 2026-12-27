using Switch2Presence.Core.Capture;
using Switch2Presence.Core.Discord;
using Switch2Presence.Core.Infrastructure;

// Herramienta de consola para comprobar en este equipo lo que las pruebas automáticas no pueden: el Discord y la capturadora reales.
Console.OutputEncoding = System.Text.Encoding.UTF8;
switch (args.FirstOrDefault())
{
    case "capturadoras": Devices(open: args.Contains("--formatos")); return 0;
    case "medir": return await MeasureAsync(args.ElementAtOrDefault(1));
    case "consola": return await Switch2Presence.Diagnostics.ConsoleTest.RunAsync(args.ElementAtOrDefault(1));
    case "discord": return await DiscordAsync(int.TryParse(args.ElementAtOrDefault(1), out var sec) ? Math.Clamp(sec, 5, 120) : 20);
    default:
        Console.WriteLine("""
            Diagnóstico de LinkPulse

              Diagnostico capturadoras              Lista los dispositivos de vídeo sin abrirlos
              Diagnostico capturadoras --formatos   Añade los formatos de las capturadoras detectadas
              Diagnostico medir [texto]             Mide la capturadora (o el dispositivo cuyo nombre contenga el texto)
              Diagnostico consola [vídeo]           Abre la consola y mide imagen, color y sonido en cada modo, en uno o dos minutos
              Diagnostico discord [segundos]   Publica Mario Kart World, Mario Kart 8 Deluxe y otra vez World, con la respuesta de Discord
            """);
        return 1;
}

static void Devices(bool open)
{
    var devices = CaptureEnumerator.Enumerate();
    if (devices.Count == 0) Console.WriteLine("Windows no detecta ningún dispositivo de vídeo.");
    foreach (var d in devices)
    {
        Console.WriteLine($"""

            {(d.IsCaptureCard ? "[CAPTURADORA]" : "[otro]")} {d.DisplayName}
              Fabricante : {d.Manufacturer ?? "desconocido"}
              USB        : VID {d.Vid ?? "-"}  PID {d.Pid ?? "-"}
              Instancia  : {d.InstanceId}
              Puntuación : {d.CaptureScore}  ({string.Join("; ", d.Evidence)})
            """);
        if (!open || !d.IsCaptureCard) continue;
        try { foreach (var g in SignalProbe.GetFormats(d.Path).GroupBy(f => f.Name)) Console.WriteLine($"  {g.Key,-8}: {string.Join(", ", g.Select(f => $"{f.Width}×{f.Height}@{f.Fps:0.##}").Distinct())}"); }
        catch (Exception ex) { Console.WriteLine("  No se pudo abrir: " + SignalProbe.Explain(ex.HResult)); }
    }
}

static async Task<int> MeasureAsync(string? text)
{
    var devices = CaptureEnumerator.Enumerate();
    var d = text is null ? devices.FirstOrDefault(x => x.IsCaptureCard) : devices.FirstOrDefault(x => x.DisplayName.Contains(text, StringComparison.OrdinalIgnoreCase));
    if (d is null) { Console.WriteLine("No se encontró la capturadora."); return 1; }
    Console.WriteLine($"Midiendo {d.DisplayName}…");
    var r = await SignalProbe.RunAsync(d.Path, TimeSpan.FromSeconds(4));
    Console.WriteLine($"""
        Resultado        : {r.Outcome}{(r.HResult != 0 ? "  " + SignalProbe.Explain(r.HResult) : "")}
        Formato usado    : {r.Format}
        Fotogramas       : {r.Frames}
        Bytes/fotograma  : mín {r.MinBytes}, media {r.AverageBytes:0}, máx {r.MaxBytes}
        Huella formatos  : {r.FormatsHash:X8}
        Enganche de señal: {(r.DecoderLocked is { } l ? l : "el dispositivo no lo informa")}
        """);
    return 0;
}

static async Task<int> DiscordAsync(int seconds)
{
    var folder = Directory.CreateTempSubdirectory("s2dp-diag-").FullName;
    var settings = new SettingsStore(Path.Combine(folder, "c.json"));
    var ok = true;
    await using (var service = new DiscordPresenceService(settings))
    {
        service.Start();
        (string Title, string Cover)[] games =
        [
            ("Mario Kart World", "https://www.nintendo.com/eu/media/images/assets/nintendo_switch_2_games/mariokartworld/1x1_NSwitch2_MarioKartWorld_image500w.jpg"),
            ("Mario Kart 8 Deluxe", "https://www.nintendo.com/eu/media/images/11_square_images/games_18/nintendo_switch_5/SQ_NSwitch_MarioKart8Deluxe_image500w.jpg")
        ];
        foreach (var (title, cover) in games.Append(games[0]))
        {
            var p = new Presence(title, AppSettings.DefaultPlatformText, cover, null, "", DateTimeOffset.UtcNow);
            service.Set(p);
            var end = DateTime.UtcNow.AddSeconds(30);
            while (service.LastResult is null || (service.Published != p && service.LastResult.Accepted)) { if (DateTime.UtcNow > end) { Console.WriteLine($"Sin conexión: {service.State}"); return 1; } await Task.Delay(100); }
            var r = service.LastResult;
            Console.WriteLine($"""
                [{DateTime.Now:HH:mm:ss}] {title}
                  Aceptada por Discord       : {r.Accepted} {r.Error}
                  Título aplicado            : {r.ReturnedName}  (juego como título: {r.GameAsName})
                  Imagen registrada          : {r.CoverRegistered}  {r.ReturnedLargeImage}
                  -> Mira tu perfil de Discord: debe verse esta portada. Cambio en {seconds} s…
                """);
            ok &= r.Accepted && r.CoverRegistered;
            await Task.Delay(seconds * 1000);
        }
        service.Set(null);
        await Task.Delay(1500);
    }
    Directory.Delete(folder, true);
    Console.WriteLine(ok ? "Discord aceptó y registró todas las portadas." : "Alguna comprobación falló.");
    return ok ? 0 : 1;
}
