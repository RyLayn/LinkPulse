using System.Runtime.InteropServices;
using System.Text;
using Switch2Presence.Core.Infrastructure;

namespace Switch2Presence.Core.Discord;

public enum SocialStatus { Connecting, Ready, Closed }

/// <summary>Conexión directa con Discord usando la cuenta. Se usa desde una sola tarea a la vez.</summary>
public interface ISocialClient : IDisposable
{
    SocialStatus Status { get; }
    string? Error { get; }
    /// <summary>Discord rechazó el permiso: hay que renovarlo.</summary>
    bool Unauthorized { get; }
    string? UserName { get; }
    void SetToken(string token, bool connect);
    void Update(Presence presence, bool gameAsName, Action<string?> done);
    void Clear();
    /// <summary>Atiende las respuestas pendientes.</summary>
    void Pump();
}

/// <summary>Puente con el SDK social oficial de Discord (discord_partner_sdk.dll). Las firmas son las de su cabecera cdiscord.h.</summary>
public sealed unsafe partial class SocialClient : ISocialClient
{
    private const string Dll = "discord_partner_sdk";
    /// <summary>La biblioteca no se puede redistribuir en el código: una copia compilada sin ella funciona solo con Discord abierto.</summary>
    public static bool Included { get; } = File.Exists(Path.Combine(AppContext.BaseDirectory, Dll + ".dll"));

    private nint _client;
    private bool _disposed;

    public SocialStatus Status { get; private set; } = SocialStatus.Connecting;
    public string? Error { get; private set; }
    public bool Unauthorized { get; private set; }

    public SocialClient(ulong applicationId)
    {
        fixed (nint* c = &_client)
        {
            Discord_Client_Init(c);
            Discord_Client_SetApplicationId(c, applicationId);
            Discord_Client_AddLogCallback(c, &OnLog, null, null, 3);
            Discord_Client_SetStatusChangedCallback(c, &OnStatus, &Free, Hold(this));
        }
    }

    public string? UserName
    {
        get
        {
            nint user;
            fixed (nint* c = &_client) Discord_Client_GetCurrentUser(c, &user);
            try { Text t; Discord_UserHandle_DisplayName(&user, &t); return Take(t) is { Length: > 0 } name ? name : null; }
            finally { Discord_UserHandle_Drop(&user); }
        }
    }

    public void SetToken(string token, bool connect)
    {
        Action<string?, int> done = (error, code) =>
        {
            if (error is null) { if (connect && !_disposed) fixed (nint* c = &_client) Discord_Client_Connect(c); }
            else if (connect || code == 401) { (Status, Error, Unauthorized) = (SocialStatus.Closed, error, code == 401); }
        };
        var bytes = Encoding.UTF8.GetBytes(token);
        fixed (nint* c = &_client)
        fixed (byte* b = bytes) Discord_Client_UpdateToken(c, 1, new Text { Ptr = b, Size = (nuint)bytes.Length }, &OnResult, &Free, Hold(done));
        CryptographicZero(bytes);
    }

    public void Update(Presence p, bool gameAsName, Action<string?> done)
    {
        // En un bloque fijo de la pila: activity, times y assets.
        var objects = stackalloc nint[3];
        nint* activity = objects, times = objects + 1, assets = objects + 2;
        Discord_Activity_Init(activity);
        Discord_ActivityTimestamps_Init(times);
        Discord_ActivityAssets_Init(assets);
        try
        {
            Discord_Activity_SetType(activity, 0);
            var title = Presence.Fit(p.GameTitle);
            var platform = Presence.Fit(p.PlatformText);
            if (gameAsName)
            {
                With(title, t => Discord_Activity_SetName(activity, *t));
                if (p.PlatformText.Length > 0) With(platform, t => Discord_Activity_SetDetails(activity, t));
                if (p.Detail is not null) With(Presence.Fit(p.Detail), t => Discord_Activity_SetState(activity, t));
            }
            else
            {
                With(title, t => Discord_Activity_SetDetails(activity, t));
                if (p.PlatformLine.Length > 0) With(Presence.Fit(p.PlatformLine), t => Discord_Activity_SetState(activity, t));
                var details = 2;
                Discord_Activity_SetStatusDisplayType(activity, &details);
            }
            if (p.ShowTime)
            {
                Discord_ActivityTimestamps_SetStart(times, (ulong)p.Start.ToUnixTimeMilliseconds());
                Discord_Activity_SetTimestamps(activity, times);
            }
            if (p.LinkButton)
            {
                var button = stackalloc nint[1];
                Discord_ActivityButton_Init(button);
                With(Presence.ButtonLabel, t => Discord_ActivityButton_SetLabel(button, *t));
                With(UpdateCheck.Page, t => Discord_ActivityButton_SetUrl(button, *t));
                Discord_Activity_AddButton(activity, button);
                Discord_ActivityButton_Drop(button);
            }
            if (p.CoverUrl is not null)
            {
                With(p.CoverUrl, t => Discord_ActivityAssets_SetLargeImage(assets, t));
                With(title, t => Discord_ActivityAssets_SetLargeText(assets, t));
            }
            if (p.SmallImage is not null)
            {
                With(p.SmallImage, t => Discord_ActivityAssets_SetSmallImage(assets, t));
                With(Presence.Fit(p.SmallText), t => Discord_ActivityAssets_SetSmallText(assets, t));
            }
            if (p.CoverUrl is not null || p.SmallImage is not null) Discord_Activity_SetAssets(activity, assets);
            Action<string?, int> answer = (error, _) => done(error);
            fixed (nint* c = &_client) Discord_Client_UpdateRichPresence(c, activity, &OnResult, &Free, Hold(answer));
        }
        finally
        {
            Discord_ActivityAssets_Drop(assets);
            Discord_ActivityTimestamps_Drop(times);
            Discord_Activity_Drop(activity);
        }
    }

    public void Clear() { fixed (nint* c = &_client) Discord_Client_ClearRichPresence(c); }
    public void Pump() => Discord_RunCallbacks();

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        fixed (nint* c = &_client)
        {
            Discord_Client_Disconnect(c);
            // Se da tiempo a despedirse para que Discord retire la actividad en el momento.
            for (var i = 0; i < 40 && Status == SocialStatus.Ready; i++) { Thread.Sleep(25); Pump(); }
            Discord_Client_Drop(c);
        }
        Pump();
    }

    private delegate void TextAction(Text* text);
    private static void With(string value, TextAction action)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        fixed (byte* b = bytes) { var t = new Text { Ptr = b, Size = (nuint)bytes.Length }; action(&t); }
    }

    private static void CryptographicZero(byte[] data) => System.Security.Cryptography.CryptographicOperations.ZeroMemory(data);
    private static string Take(Text t)
    {
        try { return t.Ptr is null ? "" : Encoding.UTF8.GetString(t.Ptr, (int)t.Size); }
        finally { Discord_Free(t.Ptr); }
    }

    private static void* Hold(object target) => (void*)GCHandle.ToIntPtr(GCHandle.Alloc(target));
    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static void Free(void* data) { if (data is not null) GCHandle.FromIntPtr((nint)data).Free(); }

    // Una excepción no puede cruzar hacia el código nativo: cerraría el programa.
    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static void OnStatus(int status, int error, int detail, void* data)
    {
        try
        {
            var me = (SocialClient)GCHandle.FromIntPtr((nint)data).Target!;
            me.Status = status switch { 3 => SocialStatus.Ready, 0 => SocialStatus.Closed, _ => SocialStatus.Connecting };
            if (status == 0 && !me._disposed) (me.Error, me.Unauthorized) = ($"conexión cerrada ({error}, {detail})", detail == 4004);
        }
        catch (Exception ex) { Log.Error("Estado de Discord", ex); }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static void OnResult(nint* result, void* data)
    {
        try
        {
            string? error = null;
            var code = 0;
            if (!Discord_ClientResult_Successful(result))
            {
                Text t;
                Discord_ClientResult_Error(result, &t);
                error = Take(t) is { Length: > 0 } text ? text : Tr("Error desconocido");
                code = Discord_ClientResult_Status(result);
            }
            Discord_ClientResult_Drop(result);
            ((Action<string?, int>)GCHandle.FromIntPtr((nint)data).Target!)(error, code);
        }
        catch (Exception ex) { Log.Error("Respuesta de Discord", ex); }
    }

    /// <summary>Solo avisos y errores. Se descarta cualquiera que pueda llevar el permiso.</summary>
    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static void OnLog(Text message, int severity, void* data)
    {
        try { if (Take(message).Trim() is { Length: > 0 } text && !text.Contains("token", StringComparison.OrdinalIgnoreCase) && !text.Contains("Bearer", StringComparison.OrdinalIgnoreCase)) Log.Warn("SDK de Discord: " + (text.Length > 300 ? text[..300] : text)); }
        catch { }
    }

    [StructLayout(LayoutKind.Sequential)] private struct Text { public byte* Ptr; public nuint Size; }

    [LibraryImport(Dll)] private static partial void Discord_Free(void* ptr);
    [LibraryImport(Dll)] private static partial void Discord_RunCallbacks();
    [LibraryImport(Dll)] private static partial void Discord_Client_Init(nint* self);
    [LibraryImport(Dll)] private static partial void Discord_Client_Drop(nint* self);
    [LibraryImport(Dll)] private static partial void Discord_Client_SetApplicationId(nint* self, ulong id);
    [LibraryImport(Dll)] private static partial void Discord_Client_Connect(nint* self);
    [LibraryImport(Dll)] private static partial void Discord_Client_Disconnect(nint* self);
    [LibraryImport(Dll)] private static partial void Discord_Client_ClearRichPresence(nint* self);
    [LibraryImport(Dll)] private static partial void Discord_Client_GetCurrentUser(nint* self, nint* user);
    [LibraryImport(Dll)] private static partial void Discord_Client_AddLogCallback(nint* self, delegate* unmanaged[Cdecl]<Text, int, void*, void> cb, delegate* unmanaged[Cdecl]<void*, void> free, void* data, int minSeverity);
    [LibraryImport(Dll)] private static partial void Discord_Client_SetStatusChangedCallback(nint* self, delegate* unmanaged[Cdecl]<int, int, int, void*, void> cb, delegate* unmanaged[Cdecl]<void*, void> free, void* data);
    [LibraryImport(Dll)] private static partial void Discord_Client_UpdateToken(nint* self, int type, Text token, delegate* unmanaged[Cdecl]<nint*, void*, void> cb, delegate* unmanaged[Cdecl]<void*, void> free, void* data);
    [LibraryImport(Dll)] private static partial void Discord_Client_UpdateRichPresence(nint* self, nint* activity, delegate* unmanaged[Cdecl]<nint*, void*, void> cb, delegate* unmanaged[Cdecl]<void*, void> free, void* data);
    [LibraryImport(Dll)] private static partial void Discord_UserHandle_DisplayName(nint* self, Text* value);
    [LibraryImport(Dll)] private static partial void Discord_UserHandle_Drop(nint* self);
    [LibraryImport(Dll)] [return: MarshalAs(UnmanagedType.U1)] private static partial bool Discord_ClientResult_Successful(nint* self);
    [LibraryImport(Dll)] private static partial void Discord_ClientResult_Error(nint* self, Text* value);
    [LibraryImport(Dll)] private static partial int Discord_ClientResult_Status(nint* self);
    [LibraryImport(Dll)] private static partial void Discord_ClientResult_Drop(nint* self);
    [LibraryImport(Dll)] private static partial void Discord_Activity_Init(nint* self);
    [LibraryImport(Dll)] private static partial void Discord_Activity_Drop(nint* self);
    [LibraryImport(Dll)] private static partial void Discord_Activity_SetName(nint* self, Text value);
    [LibraryImport(Dll)] private static partial void Discord_Activity_SetType(nint* self, int value);
    [LibraryImport(Dll)] private static partial void Discord_Activity_SetDetails(nint* self, Text* value);
    [LibraryImport(Dll)] private static partial void Discord_Activity_SetState(nint* self, Text* value);
    [LibraryImport(Dll)] private static partial void Discord_Activity_SetStatusDisplayType(nint* self, int* value);
    [LibraryImport(Dll)] private static partial void Discord_Activity_SetAssets(nint* self, nint* value);
    [LibraryImport(Dll)] private static partial void Discord_Activity_SetTimestamps(nint* self, nint* value);
    [LibraryImport(Dll)] private static partial void Discord_ActivityButton_Init(nint* self);
    [LibraryImport(Dll)] private static partial void Discord_ActivityButton_Drop(nint* self);
    [LibraryImport(Dll)] private static partial void Discord_ActivityButton_SetLabel(nint* self, Text value);
    [LibraryImport(Dll)] private static partial void Discord_ActivityButton_SetUrl(nint* self, Text value);
    [LibraryImport(Dll)] private static partial void Discord_Activity_AddButton(nint* self, nint* button);
    [LibraryImport(Dll)] private static partial void Discord_ActivityTimestamps_Init(nint* self);
    [LibraryImport(Dll)] private static partial void Discord_ActivityTimestamps_Drop(nint* self);
    [LibraryImport(Dll)] private static partial void Discord_ActivityTimestamps_SetStart(nint* self, ulong value);
    [LibraryImport(Dll)] private static partial void Discord_ActivityAssets_Init(nint* self);
    [LibraryImport(Dll)] private static partial void Discord_ActivityAssets_Drop(nint* self);
    [LibraryImport(Dll)] private static partial void Discord_ActivityAssets_SetLargeImage(nint* self, Text* value);
    [LibraryImport(Dll)] private static partial void Discord_ActivityAssets_SetLargeText(nint* self, Text* value);
    [LibraryImport(Dll)] private static partial void Discord_ActivityAssets_SetSmallImage(nint* self, Text* value);
    [LibraryImport(Dll)] private static partial void Discord_ActivityAssets_SetSmallText(nint* self, Text* value);
}
