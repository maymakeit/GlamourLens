using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using GlamourLens.Core.Game;
using GlamourLens.Core.Imaging;
using GlamourLens.Core.Mcp;
using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;
using KernelDevice = FFXIVClientStructs.FFXIV.Client.Graphics.Kernel.Device;

namespace GlamourLens;

/// <summary>
/// Copies the Try On window's rectangle out of the game's back buffer. Runs inside Dalamud's
/// draw callback, which happens in the Present hook before ImGui is drawn: the crop contains
/// the game's frame and its own UI, never other plugins' ImGui windows.
/// </summary>
internal sealed class Snapshot : IDisposable
{
    private const string TryOnAddon = "Tryon";
    private readonly record struct ModelId(nint Actor, nint DrawObject);
    private sealed record Request(TaskCompletionSource<ToolResult> Completion, Func<bool>? StillValid, ModelId Model);
    private Request? pending;

    public Snapshot() => Svc.PluginInterface.UiBuilder.Draw += OnDraw;

    public void Dispose()
    {
        Svc.PluginInterface.UiBuilder.Draw -= OnDraw;
        Interlocked.Exchange(ref pending, null)?.Completion.TrySetResult(ToolResult.Error("GlamourLens is unloading."));
    }

    public async Task<ToolResult> Take(CancellationToken ct, Func<bool>? stillValid = null)
    {
        var model = await WaitForModel(ct).ConfigureAwait(false);
        // Allow several frames for gear, camera and the UI render texture to catch up.
        await Task.Delay(750, ct).ConfigureAwait(false);

        var tcs = new TaskCompletionSource<ToolResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var request = new Request(tcs, stillValid, model);
        if (Interlocked.CompareExchange(ref pending, request, null) != null)
            throw new ToolRefusal("A Snapshot is already being taken.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(3));
        await using var _ = timeout.Token.Register(() =>
        {
            if (Interlocked.CompareExchange(ref pending, null, request) == request) tcs.TrySetResult(ToolResult.Error("Snapshot timed out (is the game window minimised?)."));
        });
        return await tcs.Task.ConfigureAwait(false);
    }

    internal static async Task WaitUntilLoaded(CancellationToken ct) =>
        await WaitForModel(ct).ConfigureAwait(false);

    private static async Task<ModelId> WaitForModel(CancellationToken ct)
    {
        var started = Environment.TickCount64;
        ModelId previous = default;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var (model, reason) = await Svc.Framework.RunOnFrameworkThread(LoadedModel).ConfigureAwait(false);
            if (model != default && model == previous) return model;
            if (Environment.TickCount64 - started >= 35000)
                throw new ToolRefusal($"Try On character did not finish loading: {reason ?? "model changed"}.");
            previous = model;
            await Task.Delay(100, ct).ConfigureAwait(false);
        }
    }

    // CharacterLoaded can remain false on a rendered Try On actor. Check the actual draw object.
    private static unsafe (ModelId Model, string? Reason) LoadedModel()
    {
        if (GameReads.DisplayBlockedReason() is { } blocked) throw new ToolRefusal(blocked);
        var manager = RaptureAtkUnitManager.Instance();
        var unit = manager == null ? null : manager->GetAddonByName(TryOnAddon);
        if (unit == null || !unit->IsVisible || unit->RootNode == null)
            throw new ToolRefusal("Try On is not visible. Use try_on first.");
        var actor = FittingRoomEffects.Current();
        if (actor == null) return (default, "no fitting-room actor");
        if (!actor->IsReadyToDraw()) return (default, "actor not ready to draw");
        var model = (FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CharacterBase*)actor->DrawObject;
        var skeleton = model->Skeleton;
        if (skeleton == null || skeleton->PartialSkeletonCount < 1 || skeleton->PartialSkeletons == null)
            return (default, "skeleton missing");
        var pose = skeleton->PartialSkeletons[0].GetHavokPose(0);
        if (pose == null || pose->ModelPose.Data == null || pose->ModelPose.Length < 1)
            return (default, "pose missing");
        return (new ModelId((nint)actor, (nint)model), null);
    }

    private void OnDraw()
    {
        var request = Interlocked.Exchange(ref pending, null);
        if (request is null) return;
        var tcs = request.Completion;
        try
        {
            tcs.TrySetResult(LoadedModel().Model != request.Model || request.StillValid?.Invoke() == false
                ? ToolResult.Error("Try On changed before capture.") : Capture());
        }
        catch (ToolRefusal ex) { tcs.TrySetResult(ToolResult.Error(ex.Message)); }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, "[GlamourLens] snapshot failed");
            tcs.TrySetResult(ToolResult.Error($"Snapshot failed: {ex.Message}"));
        }
    }

    private static unsafe ToolResult Capture()
    {
        var windows = VisibleWindows();
        var target = windows.FirstOrDefault(w => w.Name == TryOnAddon);
        if (target is null) return ToolResult.Error("Try On is not visible.");
        var overlapping = SnapshotPolicy.Overlapping(target, windows);
        if (overlapping.Count > 0)
            return ToolResult.Error($"Refused: these windows overlap Try On and would be in the picture: {string.Join(", ", overlapping)}. Use adjust_try_on_view with autoPlace true to find a clear position.");

        var device = KernelDevice.Instance();
        if (device == null || device->SwapChain == null || device->SwapChain->DXGISwapChain == null)
            return ToolResult.Error("The game's swap chain is not available.");

        var swap = (IDXGISwapChain*)device->SwapChain->DXGISwapChain;
        ID3D11Texture2D* back = null;
        ID3D11Device* d3d = null;
        ID3D11DeviceContext* ctx = null;
        ID3D11Texture2D* resolved = null;
        ID3D11Texture2D* staging = null;
        try
        {
            var iid = typeof(ID3D11Texture2D).GUID;
            ThrowIfFailed(swap->GetBuffer(0, &iid, (void**)&back), "GetBuffer");
            D3D11_TEXTURE2D_DESC desc;
            back->GetDesc(&desc);
            if (!Pixels.IsSupported((uint)desc.Format))
                return ToolResult.Error($"Unsupported back-buffer format {desc.Format} (HDR?).");

            back->GetDevice(&d3d);
            d3d->GetImmediateContext(&ctx);

            // UI coordinates are in the game's logical resolution; the back buffer may differ.
            var sx = device->Width == 0 ? 1.0 : (double)desc.Width / device->Width;
            var sy = device->Height == 0 ? 1.0 : (double)desc.Height / device->Height;
            var b = target.Bounds;
            var crop = new Rect((int)(b.X * sx), (int)(b.Y * sy), (int)Math.Ceiling(b.Width * sx), (int)Math.Ceiling(b.Height * sy))
                .ClampTo((int)desc.Width, (int)desc.Height);
            if (crop.IsEmpty) return ToolResult.Error("Try On is off-screen.");

            var source = back;
            if (desc.SampleDesc.Count > 1)
            {
                var rdesc = desc;
                rdesc.SampleDesc = new DXGI_SAMPLE_DESC(1, 0);
                rdesc.BindFlags = 0;
                rdesc.MiscFlags = 0;
                ThrowIfFailed(d3d->CreateTexture2D(&rdesc, null, &resolved), "CreateTexture2D(resolve)");
                ctx->ResolveSubresource((ID3D11Resource*)resolved, 0, (ID3D11Resource*)back, 0, desc.Format);
                source = resolved;
            }

            var sdesc = new D3D11_TEXTURE2D_DESC
            {
                Width = (uint)crop.Width, Height = (uint)crop.Height, MipLevels = 1, ArraySize = 1, Format = desc.Format,
                SampleDesc = new DXGI_SAMPLE_DESC(1, 0), Usage = D3D11_USAGE.D3D11_USAGE_STAGING,
                CPUAccessFlags = (uint)D3D11_CPU_ACCESS_FLAG.D3D11_CPU_ACCESS_READ,
            };
            ThrowIfFailed(d3d->CreateTexture2D(&sdesc, null, &staging), "CreateTexture2D(staging)");
            var box = new D3D11_BOX { left = (uint)crop.X, top = (uint)crop.Y, front = 0, right = (uint)crop.Right, bottom = (uint)crop.Bottom, back = 1 };
            ctx->CopySubresourceRegion((ID3D11Resource*)staging, 0, 0, 0, 0, (ID3D11Resource*)source, 0, &box);

            D3D11_MAPPED_SUBRESOURCE mapped;
            ThrowIfFailed(ctx->Map((ID3D11Resource*)staging, 0, D3D11_MAP.D3D11_MAP_READ, 0, &mapped), "Map");
            var rgba = new byte[crop.Width * crop.Height * 4];
            try
            {
                var format = (BackBufferFormat)(int)desc.Format;
                for (var y = 0; y < crop.Height; y++)
                {
                    var row = new ReadOnlySpan<byte>((byte*)mapped.pData + (y * mapped.RowPitch), crop.Width * 4);
                    Pixels.RowToRgba(format, row, rgba.AsSpan(y * crop.Width * 4, crop.Width * 4), crop.Width);
                }
            }
            finally
            {
                ctx->Unmap((ID3D11Resource*)staging, 0);
            }

            if (!PreviewContent.HasDetail(rgba, crop.Width, crop.Height))
                return ToolResult.Error("The Try On preview appears blank. Wait for the character to render or reset the camera.");
            var png = Png.EncodeRgba(rgba, crop.Width, crop.Height);
            return new ToolResult($"Snapshot of the Try On window, {crop.Width}x{crop.Height} px.", Png: png);
        }
        finally
        {
            if (staging != null) staging->Release();
            if (resolved != null) resolved->Release();
            if (ctx != null) ctx->Release();
            if (d3d != null) d3d->Release();
            if (back != null) back->Release();
        }
    }

    private static void ThrowIfFailed(HRESULT hr, string what)
    {
        if (hr.FAILED) throw new InvalidOperationException($"{what} failed: 0x{hr.Value:X8}");
    }

    /// <summary>Every visible game window with its depth layer and draw order.</summary>
    internal static unsafe List<ScreenWindow> VisibleWindows()
    {
        var list = new List<ScreenWindow>();
        var manager = RaptureAtkUnitManager.Instance();
        if (manager == null) return list;
        var device = KernelDevice.Instance();
        var screenW = device == null ? 0 : (int)device->Width;
        var screenH = device == null ? 0 : (int)device->Height;
        var layers = manager->AtkUnitManager.DepthLayers;
        for (var layer = 0; layer < layers.Length; layer++)
        {
            ref var units = ref layers[layer];
            for (var i = 0; i < units.Count && i < units.Entries.Length; i++)
            {
                var unit = units.Entries[i].Value;
                if (unit == null || !unit->IsVisible || unit->RootNode == null) continue;
                ushort w = 0, h = 0;
                unit->GetSize(&w, &h, true);
                if (w == 0 || h == 0) continue;
                var name = unit->NameString;
                // Screen-sized overlay layers (name plates, fly text, zone titles) have no frame of
                // their own; treating them as windows would refuse every Snapshot.
                if (screenW > 0 && w >= screenW * 0.9 && h >= screenH * 0.9 && !SnapshotPolicy.IsAlwaysSensitive(name)) continue;
                list.Add(new ScreenWindow(name, new Rect(unit->X, unit->Y, w, h), layer, i));
            }
        }

        return list;
    }
}
