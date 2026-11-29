// CharacterRuntime.Blazor browser bridge. Platform plumbing only — everything the runtime decides (requests and their
// order, timing, ACS parsing, composition) stays in the C# CharacterRuntime. This module:
//   * forwards requestAnimationFrame timestamps to .NET (it never decides what to show or when),
//   * copies one composed RGBA frame into a canvas (one ImageData per canvas, reused; one copy per changed frame),
//   * places canvases (CSS position/size) as told,
//   * holds Web Audio buffers and voices by the ids .NET assigns, starts them at the offset .NET computes, stops and releases them,
//   * resumes the AudioContext after a user gesture (browser autoplay policy),
//   * calls speechSynthesis and reports its events with performance.now() stamps.
// It keeps no timers (no setTimeout/setInterval) and no copy of the runtime's state.

let frameHandle = 0;
let frameCallback = null;
const canvases = new Map(); // canvasId -> { canvas, context, image }

// ---- animation frames -------------------------------------------------------------------------------------------------------------
function onAnimationFrame(timestamp) {
    frameHandle = requestAnimationFrame(onAnimationFrame);
    if (frameCallback) {
        try { frameCallback(timestamp); } catch (e) { console.error('CharacterRuntime frame callback failed', e); }
    }
}
export function startFrames(callback) {
    frameCallback = callback;
    if (!frameHandle) frameHandle = requestAnimationFrame(onAnimationFrame);
}
export function stopFrames() {
    if (frameHandle) cancelAnimationFrame(frameHandle);
    frameHandle = 0; frameCallback = null;
}
export function now() { return performance.now(); }

// ---- canvases ---------------------------------------------------------------------------------------------------------------------
export function attachCanvas(id) {
    const canvas = document.getElementById(id);
    if (!canvas || !canvas.getContext) return false;
    const context = canvas.getContext('2d');
    if (!context) return false;
    canvases.set(id, { canvas, context, image: null });
    return true;
}
export function detachCanvas(id) {
    const entry = canvases.get(id);
    if (entry) { entry.image = null; canvases.delete(id); }
}
export function drawFrame(id, width, height, pixels) {
    const entry = canvases.get(id);
    if (!entry) return false;
    if (entry.canvas.width !== width || entry.canvas.height !== height) { entry.canvas.width = width; entry.canvas.height = height; entry.image = null; }
    if (!entry.image) { entry.image = entry.context.createImageData(width, height); entry.bytes = new Uint8Array(entry.image.data.buffer); }
    // One copy from WebAssembly memory into the reused ImageData (through a Uint8Array view of its buffer), then one blit.
    pixels.copyTo(entry.bytes);
    entry.context.putImageData(entry.image, 0, 0);
    return true;
}
export function clearCanvas(id) {
    const entry = canvases.get(id);
    if (entry) entry.context.clearRect(0, 0, entry.canvas.width, entry.canvas.height);
}
export function placeCanvas(id, x, y, width, height, visible, pixelated) {
    const entry = canvases.get(id);
    if (!entry) return;
    const s = entry.canvas.style;
    s.left = x + 'px'; s.top = y + 'px'; s.width = width + 'px'; s.height = height + 'px';
    s.display = visible ? 'block' : 'none';
    s.imageRendering = pixelated ? 'pixelated' : 'auto';
}

// ---- Web Audio --------------------------------------------------------------------------------------------------------------------
let audio = null;           // AudioContext, created on first need
let unlockInstalled = false;
const buffers = new Map();  // clipId -> AudioBuffer
const encoded = new Map();  // clipId -> ArrayBuffer awaiting decodeAudioData
const voices = new Map();   // voiceId -> AudioBufferSourceNode

function context() {
    if (audio) return audio;
    const Context = globalThis.AudioContext || globalThis.webkitAudioContext;
    if (!Context) return null;
    try { audio = new Context(); } catch (e) { return null; }
    return audio;
}
// Autoplay policy: a context created or resumed inside a user gesture runs. The listeners are installed when the module loads, so the
// first click or key press anywhere on the page (for example the one that opens a character) unlocks audio.
function installUnlock() {
    if (unlockInstalled || typeof document === 'undefined') return;
    unlockInstalled = true;
    const unlock = () => { const c = context(); if (c && c.state === 'suspended') c.resume().catch(() => { }); };
    for (const type of ['pointerdown', 'keydown', 'touchend']) document.addEventListener(type, unlock, { capture: true, passive: true });
}
installUnlock();
// Reading the state never creates the context (a context created outside a gesture starts suspended and the browser warns).
export function audioState() {
    if (audio) return audio.state;
    return (globalThis.AudioContext || globalThis.webkitAudioContext) ? 'suspended' : 'unavailable';
}
export function audioUnlock() {
    const c = context();
    if (c && c.state === 'suspended') c.resume().catch(() => { });
    return c ? c.state : 'unavailable';
}
export function audioLoadPcm(clipId, pcm, bits, channels, rate) {
    if (typeof AudioBuffer === 'undefined') return false;
    const bytes = pcm.slice();
    const size = bits / 8, frames = Math.floor(bytes.length / size / channels);
    if (frames < 1) return false;
    // An AudioBuffer needs no AudioContext, so clips can be prepared before audio is unlocked.
    const buffer = new AudioBuffer({ numberOfChannels: channels, length: frames, sampleRate: rate });
    const view = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength);
    for (let ch = 0; ch < channels; ch++) {
        const out = buffer.getChannelData(ch);
        for (let i = 0, p = ch * size; i < frames; i++, p += size * channels)
            out[i] = bits === 16 ? view.getInt16(p, true) / 32768 : (bytes[p] - 128) / 128;
    }
    buffers.set(clipId, buffer);
    return true;
}
export function audioStoreEncoded(clipId, data) {
    const bytes = data.slice();
    encoded.set(clipId, bytes.buffer);
}
export async function audioDecode(clipId) {
    const c = context(), data = encoded.get(clipId);
    encoded.delete(clipId);
    if (!c || !data) return false;
    try { buffers.set(clipId, await c.decodeAudioData(data)); return true; } catch (e) { return false; }
}
export function audioPlay(voiceId, clipId, offsetSeconds) {
    const c = context(), buffer = buffers.get(clipId);
    if (!c || !buffer || c.state !== 'running') return false;
    audioStop(voiceId);
    const source = c.createBufferSource();
    source.buffer = buffer;
    source.connect(c.destination);
    source.onended = () => { if (voices.get(voiceId) === source) voices.delete(voiceId); source.disconnect(); };
    voices.set(voiceId, source);
    source.start(0, Math.max(0, offsetSeconds));
    return true;
}
export function audioStop(voiceId) {
    const source = voices.get(voiceId);
    if (!source) return;
    voices.delete(voiceId);
    try { source.stop(); } catch (e) { }
    source.disconnect();
}
export function audioRelease(clipId) { buffers.delete(clipId); encoded.delete(clipId); }
export function audioClose() {
    for (const id of [...voices.keys()]) audioStop(id);
    buffers.clear(); encoded.clear();
    if (audio) { audio.close().catch(() => { }); audio = null; }
}

// ---- speech synthesis ---------------------------------------------------------------------------------------------------------------
let speechCallback = null;
const utterances = new Map(); // utteranceId -> SpeechSynthesisUtterance (kept alive until it ends)

function report(kind, id, charIndex, detail) {
    if (speechCallback) {
        try { speechCallback(kind + '|' + id + '|' + charIndex + '|' + (detail || ''), performance.now()); } catch (e) { console.error(e); }
    }
}
export function speechInitialize(callback) {
    speechCallback = callback;
    const s = globalThis.speechSynthesis;
    if (!s) return false;
    s.addEventListener?.('voiceschanged', () => report('voices', 0, 0, ''));
    return true;
}
export function speechVoices() {
    const s = globalThis.speechSynthesis;
    if (!s) return [];
    const list = [];
    for (const v of s.getVoices()) list.push(v.voiceURI, v.name, v.lang, v.default ? '1' : '0', v.localService ? '1' : '0');
    return list;
}
export function speechSpeak(id, text, voiceUri, rate) {
    const s = globalThis.speechSynthesis;
    if (!s) return false;
    const u = new SpeechSynthesisUtterance(text);
    const voice = s.getVoices().find(v => v.voiceURI === voiceUri);
    if (voice) { u.voice = voice; u.lang = voice.lang; }
    u.rate = rate;
    u.onstart = () => report('start', id, 0, '');
    u.onboundary = e => report('boundary', id, e.charIndex, e.name);
    u.onend = () => { utterances.delete(id); report('end', id, 0, ''); };
    u.onerror = e => { utterances.delete(id); report('error', id, 0, e.error); };
    utterances.set(id, u);
    s.speak(u);
    return true;
}
export function speechCancel() {
    const s = globalThis.speechSynthesis;
    if (s) s.cancel();
}
export function speechDispose() {
    speechCancel();
    utterances.clear();
    speechCallback = null;
}

// ---- diagnostics ------------------------------------------------------------------------------------------------------------------
export function memory() {
    const m = performance.memory;
    let wasm = -1;
    try { wasm = globalThis.getDotnetRuntime?.(0)?.Module?.HEAPU8?.byteLength ?? -1; } catch (e) { }
    return [m ? m.usedJSHeapSize : -1, m ? m.totalJSHeapSize : -1, wasm];
}
export function releaseAll() {
    stopFrames();
    canvases.clear();
    audioClose();
    speechDispose();
}
