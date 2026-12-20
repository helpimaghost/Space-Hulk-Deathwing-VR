# FSR for Space Hulk: Deathwing VR

Launcher 0.30 replaces the DLSS checkbox with an **Upscaler** picker (Off / DLSS / FSR) beside the
render-scale picker. The launcher side is done. The `d3d11.dll` proxy does not run FSR yet, and there is no
`fsr` release yet. Until both exist, picking FSR shows what is missing and changes nothing; Off and DLSS work
as before.

## Why Guns of Eschaton's FSR files cannot be dropped in

| | Guns of Eschaton | Space Hulk: Deathwing EE |
|---|---|---|
| Graphics API | Direct3D 12 | Direct3D 11 only (Unreal Engine 4.14) |
| DLSS | The game's own DLSS plugin | Our `d3d11.dll` proxy, which replaces the game's TAA pass and calls NGX for D3D11 |
| How FSR gets in | `version.dll` (goefsr) stands in for NVIDIA's NGX driver module and sends the game's D3D12 DLSS calls to AMD's FidelityFX API | Has to be a second backend inside the proxy |

AMD's FSR 3.1 / FSR 4 runtime (`amd_fidelityfx_loader_dx12.dll` + `amd_fidelityfx_upscaler_dx12.dll`, the
same files GoE ships) has only a Direct3D 12 backend (and Vulkan). Nothing in it accepts Direct3D 11
resources, so the proxy has to hand its D3D11 frames to a D3D12 device of its own.

## Proxy work (needs the proxy's source)

Add FSR at the point where the proxy evaluates DLSS. Everything the proxy already does stays shared: the TAA
replacement, jitter, the full-screen motion vectors it builds, depth, exposure, the reactive mask, full-res
post, and one instance per eye under UEVR. goefsr already maps exactly these DLSS inputs onto
`ffxDispatchDescUpscale` (jitter, motion-vector scale, pre-exposure, subrects, reset). Reuse that code for
the FidelityFX side. What is new is the D3D11 → D3D12 bridge:

1. **Read `Upscaler=` from `dlss_proxy.ini`** (missing = DLSS). With FSR, never initialise NGX.
2. **Load AMD's runtime** from the proxy's folder: `LoadLibrary("amd_fidelityfx_loader_dx12.dll")`, then
   `GetProcAddress` for `ffxCreateContext` / `ffxDispatch` / `ffxQuery` / `ffxDestroyContext`, as goefsr does.
3. **D3D12 device on the game's adapter.** Get the LUID from the game's D3D11 device (`IDXGIDevice::GetAdapter`),
   call `D3D12CreateDevice` on that adapter, and create a command queue, an allocator and a command list.
   No swapchain: UEVR keeps seeing only the game's D3D11 swapchain. Check this in the headset.
4. **Shared fence.** Create it on D3D12 with `D3D12_FENCE_FLAG_SHARED` and open it in D3D11 with
   `ID3D11Device5::OpenSharedFence`.
5. **Shared textures, one set per eye.** Create them on one side with NT-handle sharing and open them on the
   other (`D3D11_RESOURCE_MISC_SHARED_NTHANDLE` + `IDXGIResource1::CreateSharedHandle` → `ID3D12Device::OpenSharedHandle`,
   or the reverse):
   - colour: render size, the HDR scene-colour format (FP16)
   - depth: render size, **R32_FLOAT**. The engine creates its depth buffer without sharing, so a small D3D11
     pass copies the scene depth into it.
   - motion vectors: the full-screen MV texture the proxy already builds for DLSS (UE4.14 writes velocity
     only for moving objects)
   - reactive mask (R8) and exposure (1×1 R32_FLOAT), when the proxy has them for DLSS; otherwise set
     `FFX_UPSCALE_ENABLE_AUTO_EXPOSURE`
   - output: output size, FP16, with UAV access (`D3D11_BIND_UNORDERED_ACCESS` at creation)
6. **Per eye, per frame:**
   1. D3D11: copy or convert the inputs into the shared textures.
   2. D3D11: `ID3D11DeviceContext4::Signal(fence, ++n)`, then `Flush()`.
   3. D3D12: `queue->Wait(fence, n)`, record `ffxDispatch(upscale)`, execute, `queue->Signal(fence, ++n)`.
   4. D3D11: `ID3D11DeviceContext4::Wait(fence, n)`, then copy the shared output to where the DLSS output
      goes now, or make that texture the shared one.
7. **Context flags.** `FFX_UPSCALE_ENABLE_HIGH_DYNAMIC_RANGE`, `FFX_UPSCALE_ENABLE_DEPTH_INVERTED` and
   `FFX_UPSCALE_ENABLE_DEPTH_INFINITE` (UE4 uses reversed, infinite-far Z). Also set
   `viewSpaceToMetersFactor = 0.01` (UE units are cm) and `cameraFovAngleVertical` from the projection.
   Use one context per eye, because FSR keeps history per context.
8. **Version.** The upscaler DLL offers FSR 4 on Radeon RX 9000 and FSR 3.1 elsewhere. Log what
   `ffxQuery` (`ffxQueryDescGetVersions`) reports, as goefsr does.
9. **Fallback.** If any step fails (no D3D12, DLLs missing, `ffxCreateContext` fails), log it to
   `dlss_proxy.log` and run the game's TAA, never crash. The toggle key (End) switches FSR / TAA as it does
   for DLSS.
10. **The five screen percentages** (100 / 87.5 / 75 / 62.5 / 50) stay as they are. FSR 3.1+ takes any ratio
    from 1.0 to 3.0, so the full-res post path needs no new values.

## What the launcher expects (0.30)

- **`dlss_proxy.ini`** ships a line `Upscaler=DLSS` (`DLSS` or `FSR`) in `[DLSS]`. The launcher only ever
  rewrites that line and never adds it, so the line being there is how it knows the installed proxy can run
  FSR. A DLSS package update brings `Upscaler=DLSS` back, and the launcher sets FSR again afterwards.
- **Release tagged `fsr`** in this repo, with one asset named `SpaceHulkDeathwing-FSR-<version>.zip` that holds
  `amd_fidelityfx_loader_dx12.dll`, `amd_fidelityfx_upscaler_dx12.dll` and AMD's license (any file with
  "license" in its name). The launcher unpacks every `.dll` and license file next to the game exe and skips
  `d3d11.dll` / `dlss_proxy.ini`, because the proxy only ever comes from the `dlss` release. The zip is
  downloaded the first time FSR is picked, and Update keeps it current after that.
- **Off** still means `d3d11.dll` renamed to `d3d11.dll.disabled`, with `r.ScreenPercentage 100`.
- **Quality** is still `r.ScreenPercentage` in the profile's `user_script.txt`. For FSR, the launcher shows the
  values as Native AA / Ultra Quality / Quality / Balanced / Performance.

## Release order

1. Proxy with FSR and the `Upscaler=DLSS` line → update the `dlss` release.
2. `fsr` release with the AMD zip.
3. Launcher 0.30 → the `Launcher` release (exe + source.zip), named "Launcher 0.30" so that older launchers
   offer the update.
