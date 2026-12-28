import { createWowUiSkwasmHost, registerWasmImports } from './wowui-skwasm.js';

const canvas = document.querySelector('#app');
let managedExports = null;

function measureViewport() {
    return {
        width: Math.max(1, window.innerWidth),
        height: Math.max(1, window.innerHeight),
        dpr: window.devicePixelRatio || 1,
    };
}

try {
    const initial = measureViewport();
    const host = createWowUiSkwasmHost(canvas, {
        preferWebGl2: true,
        logicalWidth: initial.width,
        logicalHeight: initial.height,
        devicePixelRatio: initial.dpr,
        onFrame: (ts) => managedExports?.WowUI?.Platform?.Browser?.BrowserWasmJsNative?.OnAnimationFrame?.(ts),
        onResize: (w, h, dpr) => managedExports?.WowUI?.Platform?.Browser?.BrowserWasmJsNative?.OnViewportResize?.(w, h, dpr),
        onPointer: (p) => managedExports?.WowUI?.Platform?.Browser?.BrowserWasmJsNative?.OnPointerEvent?.(p.kind, p.pointerId, p.logicalX, p.logicalY, p.clickCount, p.modifiers),
        onWheel: (w) => managedExports?.WowUI?.Platform?.Browser?.BrowserWasmJsNative?.OnWheelEvent?.(w.logicalX, w.logicalY, w.deltaX, w.deltaY),
        onKey: (k) => managedExports?.WowUI?.Platform?.Browser?.BrowserWasmJsNative?.OnKeyEvent?.(k.isDown, k.code, k.key, k.modifiers),
        onImeCompositionStart: () => managedExports?.WowUI?.Platform?.Browser?.BrowserWasmJsNative?.OnImeCompositionStart?.(),
        onImeCompositionUpdate: (text, caret) => managedExports?.WowUI?.Platform?.Browser?.BrowserWasmJsNative?.OnImeCompositionUpdate?.(text, caret),
        onImeCompositionEnd: (committed) => managedExports?.WowUI?.Platform?.Browser?.BrowserWasmJsNative?.OnImeCompositionEnd?.(committed),
        onImeDirectInput: (text) => managedExports?.WowUI?.Platform?.Browser?.BrowserWasmJsNative?.OnImeDirectInput?.(text),
        onAriaInvoke: (nodeId) => managedExports?.WowUI?.Platform?.Browser?.BrowserWasmJsNative?.OnAriaInvoke?.(nodeId) ?? false,
    });

    window.addEventListener('resize', () => {
        const next = measureViewport();
        const resized = host.configureCanvas(next.width, next.height, next.dpr);
        managedExports?.WowUI?.Platform?.Browser?.BrowserWasmJsNative?.OnViewportResize?.(
            resized.logicalWidth, resized.logicalHeight, resized.devicePixelRatio);
    });

    const { dotnet } = await import('./_framework/dotnet.js');
    const { setModuleImports, getAssemblyExports } = await dotnet
        .withDiagnosticTracing(false)
        .create();

    registerWasmImports(setModuleImports, host);
    managedExports = await getAssemblyExports('WowUI.Platform.Browser');
    document.querySelector('#load')?.remove();
    await dotnet.runMain();
} catch (error) {
    console.error(error);
    const small = document.querySelector('small');
    if (small) small.textContent = '播放器加载失败，请检查网络并刷新页面。';
}
