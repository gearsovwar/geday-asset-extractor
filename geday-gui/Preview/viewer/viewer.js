// E-Day preview pane: images, audio and glTF models, driven by messages from the app.
//
// Host -> page (chrome.webview.postMessage or window.gedayShow for tests):
//   { type: "theme", colors: {...}, light: bool }
//   { type: "compact", value: bool }                 small embedded pane vs. full window
//   { type: "show", kind: "image"|"audio"|"model"|"file"|"empty"|"loading",
//     url?, name?, info?, ext?, text? }
// Page -> host:
//   { type: "ready" } once loaded, { type: "error", message } when something can't be shown.

import * as THREE from "three";
import { GLTFLoader } from "three/addons/loaders/GLTFLoader.js";
import { OrbitControls } from "three/addons/controls/OrbitControls.js";
import { RoomEnvironment } from "three/addons/environments/RoomEnvironment.js";

const $ = (id) => document.getElementById(id);
const host = window.chrome?.webview;
const post = (msg) => host?.postMessage(msg);
let showToken = 0; // bumps on every show; stale async loads check it and bail

function setMode(mode) {
  document.body.dataset.mode = mode;
  if (mode !== "model") model.pause();
  if (mode !== "audio") audio.stop();
}

function caption(name, info) {
  $("capName").textContent = name ?? "";
  $("capInfo").textContent = info ?? "";
}

function fail(message) {
  $("errorText").textContent = message;
  setMode("error");
  post({ type: "error", message });
}

const fmtTime = (s) => {
  if (!isFinite(s)) s = 0;
  const m = Math.floor(s / 60);
  return `${m}:${(s - m * 60).toFixed(1).padStart(4, "0")}`;
};

// ------------------------------------------------------------------ theme

function applyTheme(colors, light) {
  const map = {
    window: "--window", surface: "--surface", input: "--input", hover: "--hover", back: "--back",
    border: "--border", borderStrong: "--border-strong", text: "--text", muted: "--muted", dim: "--dim",
    accent: "--accent", onAccent: "--on-accent", success: "--success", warning: "--warning", error: "--error",
  };
  for (const [k, v] of Object.entries(colors ?? {}))
    if (map[k] && typeof v === "string") document.documentElement.style.setProperty(map[k], v);
  document.body.classList.toggle("light", !!light);
  model.onTheme();
  audio.redraw();
}

const css = (name) => getComputedStyle(document.documentElement).getPropertyValue(name).trim();

// ------------------------------------------------------------------ image

const image = (() => {
  const stage = $("imageStage"), canvas = $("imageCanvas"), ctx = canvas.getContext("2d", { willReadFrequently: true });
  let img = null, source = null, channel = "rgba";
  let scale = 1, ox = 0, oy = 0, fitted = true;

  function render() {
    if (!img) return;
    canvas.width = img.naturalWidth;
    canvas.height = img.naturalHeight;
    ctx.clearRect(0, 0, canvas.width, canvas.height);
    ctx.drawImage(img, 0, 0);
    if (channel === "rgba") return;
    source ??= ctx.getImageData(0, 0, canvas.width, canvas.height);
    const out = new ImageData(new Uint8ClampedArray(source.data), source.width, source.height);
    const d = out.data;
    const pick = { r: 0, g: 1, b: 2, a: 3 }[channel];
    for (let i = 0; i < d.length; i += 4) {
      if (channel === "rgb") { d[i + 3] = 255; continue; }
      const v = d[i + pick];
      d[i] = d[i + 1] = d[i + 2] = v;
      d[i + 3] = 255;
    }
    ctx.putImageData(out, 0, 0);
  }

  function place() {
    canvas.style.transform = `translate(${ox}px, ${oy}px) scale(${scale})`;
    canvas.classList.toggle("pixelated", scale >= 2);
  }

  function fit() {
    if (!img) return;
    const r = stage.getBoundingClientRect(), pad = 12;
    scale = Math.min((r.width - pad * 2) / img.naturalWidth, (r.height - pad * 2) / img.naturalHeight, 1) || 1;
    ox = (r.width - img.naturalWidth * scale) / 2;
    oy = (r.height - img.naturalHeight * scale) / 2;
    fitted = true;
    place();
  }

  function zoomAt(factor, cx, cy) {
    const ns = Math.min(Math.max(scale * factor, 0.02), 32);
    ox = cx - (cx - ox) * (ns / scale);
    oy = cy - (cy - oy) * (ns / scale);
    scale = ns;
    fitted = false;
    place();
  }

  stage.addEventListener("wheel", (e) => {
    e.preventDefault();
    const r = stage.getBoundingClientRect();
    zoomAt(e.deltaY < 0 ? 1.2 : 1 / 1.2, e.clientX - r.left, e.clientY - r.top);
  }, { passive: false });
  stage.addEventListener("dblclick", fit);
  let drag = null;
  stage.addEventListener("pointerdown", (e) => { drag = { x: e.clientX - ox, y: e.clientY - oy }; stage.setPointerCapture(e.pointerId); stage.classList.add("dragging"); });
  stage.addEventListener("pointermove", (e) => { if (!drag) return; ox = e.clientX - drag.x; oy = e.clientY - drag.y; fitted = false; place(); });
  stage.addEventListener("pointerup", () => { drag = null; stage.classList.remove("dragging"); });
  new ResizeObserver(() => { if (fitted) fit(); }).observe(stage);

  for (const b of $("channels").querySelectorAll("button")) {
    b.addEventListener("click", () => {
      channel = b.dataset.ch;
      for (const o of $("channels").querySelectorAll("button")) o.classList.toggle("on", o === b);
      render();
    });
  }
  $("imageFit").addEventListener("click", fit);
  $("image100").addEventListener("click", () => {
    if (!img) return;
    const r = stage.getBoundingClientRect();
    scale = 1; fitted = false;
    ox = (r.width - img.naturalWidth) / 2; oy = (r.height - img.naturalHeight) / 2;
    place();
  });

  return {
    async show(url, token) {
      const el = new Image();
      el.crossOrigin = "anonymous"; // files come from another virtual host; keeps the canvas readable for channel views
      el.decoding = "async";
      el.src = url;
      await el.decode();
      if (token !== showToken) return null;
      img = el; source = null;
      setMode("image");
      render();
      fit();
      return `${el.naturalWidth} × ${el.naturalHeight}`;
    },
  };
})();

// ------------------------------------------------------------------ audio

const audio = (() => {
  const player = $("player"), wave = $("wave"), playBtn = $("play");
  let peaks = null, duration = 0, raf = 0;

  function draw() {
    const dpr = window.devicePixelRatio || 1;
    const w = Math.max(1, Math.floor(wave.clientWidth * dpr)), h = Math.max(1, Math.floor(wave.clientHeight * dpr));
    if (wave.width !== w || wave.height !== h) { wave.width = w; wave.height = h; }
    const g = wave.getContext("2d");
    g.clearRect(0, 0, w, h);
    if (!peaks) return;
    const mid = h / 2, played = duration > 0 ? player.currentTime / duration : 0;
    const accent = css("--accent"), dim = css("--border-strong");
    const cols = peaks.length / 2;
    for (let x = 0; x < w; x++) {
      const i = Math.floor((x / w) * cols);
      const lo = peaks[i * 2], hi = peaks[i * 2 + 1];
      g.fillStyle = x / w <= played ? accent : dim;
      g.fillRect(x, mid - hi * mid * 0.92, 1, Math.max(1, (hi - lo) * mid * 0.92));
    }
    g.fillStyle = css("--text");
    g.fillRect(Math.floor(played * w), 0, Math.max(1, dpr), h);
  }

  function tick() {
    $("time").textContent = `${fmtTime(player.currentTime)} / ${fmtTime(duration)}`;
    draw();
    if (!player.paused) raf = requestAnimationFrame(tick);
  }

  function computePeaks(buffer, columns = 2048) {
    const out = new Float32Array(columns * 2);
    const chans = [...Array(buffer.numberOfChannels).keys()].map((c) => buffer.getChannelData(c));
    const per = Math.max(1, Math.floor(buffer.length / columns));
    for (let c = 0; c < columns; c++) {
      let lo = 1, hi = -1;
      const start = c * per, end = Math.min(buffer.length, start + per);
      for (const d of chans) for (let i = start; i < end; i++) { const v = d[i]; if (v < lo) lo = v; if (v > hi) hi = v; }
      out[c * 2] = lo > hi ? 0 : lo; out[c * 2 + 1] = lo > hi ? 0 : hi;
    }
    return out;
  }

  function seek(e) {
    if (!duration) return;
    const r = wave.getBoundingClientRect();
    player.currentTime = Math.min(Math.max((e.clientX - r.left) / r.width, 0), 1) * duration;
    tick();
  }
  let seeking = false;
  wave.addEventListener("pointerdown", (e) => { seeking = true; wave.setPointerCapture(e.pointerId); seek(e); });
  wave.addEventListener("pointermove", (e) => { if (seeking) seek(e); });
  wave.addEventListener("pointerup", () => { seeking = false; });

  playBtn.addEventListener("click", () => toggle());
  $("loop").addEventListener("click", (e) => { player.loop = !player.loop; e.currentTarget.classList.toggle("on", player.loop); });
  $("volume").addEventListener("input", (e) => { player.volume = +e.target.value; });
  player.volume = 0.8;
  player.addEventListener("play", () => { playBtn.textContent = "❚❚"; playBtn.setAttribute("aria-label", "Pause"); tick(); });
  player.addEventListener("pause", () => { playBtn.textContent = "▶"; playBtn.setAttribute("aria-label", "Play"); tick(); });
  player.addEventListener("ended", tick);
  new ResizeObserver(draw).observe(wave);

  function toggle() { if (player.paused) player.play().catch(() => {}); else player.pause(); }

  return {
    toggle,
    redraw: draw,
    stop() { if (!player.paused) player.pause(); },
    async show(url, token) {
      peaks = null; duration = 0;
      player.src = url;
      const data = await (await fetch(url)).arrayBuffer();
      const ctx = new (window.AudioContext || window.webkitAudioContext)();
      try {
        const buf = await ctx.decodeAudioData(data);
        if (token !== showToken) return null;
        peaks = computePeaks(buf);
        duration = buf.duration;
        setMode("audio");
        tick();
        return `${buf.duration.toFixed(2)} s · ${buf.sampleRate / 1000} kHz · ${buf.numberOfChannels === 1 ? "mono" : buf.numberOfChannels === 2 ? "stereo" : buf.numberOfChannels + " ch"}`;
      } finally {
        ctx.close();
      }
    },
  };
})();

// ------------------------------------------------------------------ 3D model

const model = (() => {
  const canvas = $("gl");
  let renderer = null, scene, camera, controls, grid, envTex;
  const timer = new THREE.Timer();
  let root = null, skeleton = null, mixer = null, action = null, clips = [];
  let wire = false, showGrid = true, spin = false, needsRender = true, running = false;
  let webglError = null;

  function init() {
    if (renderer || webglError) return !webglError;
    try {
      renderer = new THREE.WebGLRenderer({ canvas, antialias: true, powerPreference: "high-performance" });
    } catch (e) {
      webglError = "3D preview needs WebGL, which isn't available on this machine (" + (e.message || e) + ").";
      return false;
    }
    renderer.setPixelRatio(Math.min(window.devicePixelRatio || 1, 2));
    renderer.outputColorSpace = THREE.SRGBColorSpace;
    renderer.toneMapping = THREE.ACESFilmicToneMapping;
    scene = new THREE.Scene();
    const pmrem = new THREE.PMREMGenerator(renderer);
    envTex = pmrem.fromScene(new RoomEnvironment(), 0.04).texture;
    scene.environment = envTex;
    pmrem.dispose();
    const sun = new THREE.DirectionalLight(0xffffff, 1.4);
    sun.position.set(3, 5, 4);
    scene.add(sun);
    camera = new THREE.PerspectiveCamera(45, 1, 0.01, 10000);
    controls = new OrbitControls(camera, canvas);
    controls.enableDamping = true;
    controls.addEventListener("change", () => { needsRender = true; loop(); });
    controls.addEventListener("start", () => { if (spin) setSpin(false); });
    new ResizeObserver(resize).observe(canvas);
    onTheme();
    return true;
  }

  function resize() {
    if (!renderer) return;
    const w = canvas.clientWidth || 1, h = canvas.clientHeight || 1;
    renderer.setSize(w, h, false);
    camera.aspect = w / h;
    camera.updateProjectionMatrix();
    needsRender = true;
    loop();
  }

  function onTheme() {
    if (!scene) return;
    scene.background = new THREE.Color(css("--back") || "#0d0e10");
    if (grid) makeGrid(grid.userData.size);
    needsRender = true;
    loop();
  }

  function makeGrid(size) {
    if (grid) { scene.remove(grid); grid.geometry.dispose(); grid.material.dispose(); }
    grid = new THREE.GridHelper(size, 20, new THREE.Color(css("--border-strong") || "#3d4047"), new THREE.Color(css("--border") || "#2b2d32"));
    grid.userData.size = size;
    grid.visible = showGrid;
    scene.add(grid);
  }

  function disposeRoot() {
    if (!root) return;
    scene.remove(root);
    root.traverse((o) => {
      o.geometry?.dispose();
      for (const m of [].concat(o.material ?? [])) {
        for (const v of Object.values(m)) if (v?.isTexture) v.dispose();
        m.dispose();
      }
    });
    if (skeleton) { scene.remove(skeleton); skeleton.dispose?.(); skeleton = null; }
    mixer?.stopAllAction();
    mixer = null; action = null; clips = []; root = null;
  }

  function frame() {
    if (!root) return;
    const box = new THREE.Box3().setFromObject(root);
    if (box.isEmpty()) return;
    const size = box.getSize(new THREE.Vector3()), center = box.getCenter(new THREE.Vector3());
    const radius = Math.max(size.length() / 2, 1e-3);
    const dist = radius / Math.sin(THREE.MathUtils.degToRad(camera.fov / 2)) * 1.05;
    camera.near = Math.max(radius / 1000, 1e-4);
    camera.far = radius * 100;
    camera.position.copy(center).add(new THREE.Vector3(0.9, 0.55, 1).normalize().multiplyScalar(dist));
    camera.updateProjectionMatrix();
    controls.target.copy(center);
    controls.update();
    makeGrid(Math.max(size.x, size.z) * 2.5);
    grid.position.y = box.min.y;
    needsRender = true;
    loop();
  }

  function setWire(v) {
    wire = v;
    $("mWire").classList.toggle("on", v);
    root?.traverse((o) => { for (const m of [].concat(o.material ?? [])) m.wireframe = v; });
    needsRender = true; loop();
  }
  function setGrid(v) { showGrid = v; $("mGrid").classList.toggle("on", v); if (grid) grid.visible = v; needsRender = true; loop(); }
  function setSpin(v) { spin = v; controls.autoRotate = v; controls.autoRotateSpeed = 1.5; $("mSpin").classList.toggle("on", v); loop(); }
  function setSkeleton(v) {
    $("mSkel").classList.toggle("on", v && !!skeleton);
    if (skeleton) skeleton.visible = v;
    needsRender = true; loop();
  }

  // Render on demand: only while something moves (damping, spin, animation).
  function loop() {
    if (running || !renderer || document.body.dataset.mode !== "model") return;
    running = true;
    const step = (ts) => {
      if (document.body.dataset.mode !== "model") { running = false; return; }
      timer.update(ts);
      const dt = Math.min(timer.getDelta(), 0.1); // no jump after a pause
      const animating = !!(action && !action.paused);
      if (animating) { mixer.update(dt * playbackSpeed()); syncTimeline(); }
      const moved = controls.update();
      if (moved || needsRender || animating || spin) {
        renderer.render(scene, camera);
        needsRender = false;
      }
      if (moved || animating || spin) requestAnimationFrame(step);
      else running = false;
    };
    timer.update();
    requestAnimationFrame(step);
  }

  // ---- animation UI
  const playbackSpeed = () => +$("aSpeed").value || 1;
  function syncTimeline() {
    if (!action) return;
    const d = action.getClip().duration || 1;
    $("aTime").value = String((action.time % d) / d);
    $("aLabel").textContent = `${action.time.toFixed(2)} / ${d.toFixed(2)}s`;
  }
  function setPlaying(p) {
    if (!action) return;
    action.paused = !p;
    $("aPlay").textContent = p ? "❚❚" : "▶";
    $("aPlay").setAttribute("aria-label", p ? "Pause" : "Play");
    loop();
  }
  function selectClip(i) {
    if (!mixer || !clips[i]) return;
    mixer.stopAllAction();
    action = mixer.clipAction(clips[i]);
    action.reset().play();
    setPlaying(true);
  }
  $("aClip").addEventListener("change", (e) => selectClip(+e.target.value));
  $("aPlay").addEventListener("click", () => setPlaying(action?.paused ?? false));
  $("aTime").addEventListener("input", (e) => {
    if (!action) return;
    action.paused = true; setPlaying(false);
    action.time = +e.target.value * (action.getClip().duration || 0);
    mixer.update(0);
    syncTimeline();
    needsRender = true; loop();
  });

  $("mFrame").addEventListener("click", frame);
  $("mWire").addEventListener("click", () => setWire(!wire));
  $("mGrid").addEventListener("click", () => setGrid(!showGrid));
  $("mSpin").addEventListener("click", () => setSpin(!spin));
  $("mSkel").addEventListener("click", () => setSkeleton(!(skeleton?.visible)));

  function stats(gltf) {
    let verts = 0, tris = 0, meshes = 0, bones = 0;
    const mats = new Set(), texs = new Set();
    gltf.scene.traverse((o) => {
      if (o.isMesh) {
        meshes++;
        const g = o.geometry;
        verts += g.attributes.position?.count ?? 0;
        tris += g.index ? g.index.count / 3 : (g.attributes.position?.count ?? 0) / 3;
        for (const m of [].concat(o.material)) {
          mats.add(m);
          for (const v of Object.values(m)) if (v?.isTexture) texs.add(v);
        }
      }
      if (o.isBone) bones++;
    });
    const lines = [
      `${verts.toLocaleString()} verts · ${Math.round(tris).toLocaleString()} tris`,
      `${meshes} mesh${meshes === 1 ? "" : "es"} · ${mats.size} material${mats.size === 1 ? "" : "s"} · ${texs.size} texture${texs.size === 1 ? "" : "s"}`,
    ];
    if (bones) lines.push(`${bones} bones`);
    if (gltf.animations.length) lines.push(`${gltf.animations.length} animation${gltf.animations.length === 1 ? "" : "s"}`);
    $("mStats").textContent = lines.join("\n");
    return `${Math.round(tris).toLocaleString()} tris` + (bones ? ` · ${bones} bones` : "") +
      (gltf.animations.length ? ` · ${gltf.animations.length} anim` : "");
  }

  return {
    onTheme,
    pause() { running = false; },
    toggleAnim() { if (action) setPlaying(action.paused); },
    key(k) {
      if (k === "f") frame(); else if (k === "w") setWire(!wire); else if (k === "g") setGrid(!showGrid);
      else if (k === "r") setSpin(!spin); else if (k === "s") setSkeleton(!(skeleton?.visible));
    },
    async show(url, token) {
      if (!init()) throw new Error(webglError);
      const gltf = await new GLTFLoader().loadAsync(url);
      if (token !== showToken) return null;
      disposeRoot();
      root = gltf.scene;
      scene.add(root);
      if (wire) setWire(true);

      let hasSkin = false;
      root.traverse((o) => { if (o.isSkinnedMesh) hasSkin = true; });
      if (hasSkin) {
        skeleton = new THREE.SkeletonHelper(root);
        skeleton.visible = false;
        // Draw the bones on top of the mesh, or they're hidden inside it.
        skeleton.material.depthTest = false;
        skeleton.material.depthWrite = false;
        skeleton.material.transparent = true;
        skeleton.renderOrder = 999;
        scene.add(skeleton);
      }
      $("mSkel").disabled = !hasSkin;
      $("mSkel").classList.remove("on");

      clips = gltf.animations;
      const panel = $("anim");
      panel.hidden = clips.length === 0;
      if (clips.length) {
        mixer = new THREE.AnimationMixer(root);
        $("aClip").replaceChildren(...clips.map((c, i) => new Option(c.name || `Animation ${i + 1}`, String(i))));
        selectClip(0);
      }

      setMode("model");
      resize();
      frame();
      return stats(gltf);
    },
  };
})();

// ------------------------------------------------------------------ dispatch

async function show(msg) {
  const token = ++showToken;
  const name = msg.name ?? "";
  try {
    switch (msg.kind) {
      case "empty":
        caption("", "");
        $("emptyText").textContent = msg.text || "Exports appear here as they land";
        setMode("empty");
        return;
      case "loading":
        caption(name, msg.info);
        $("loadingText").textContent = msg.text || "Loading…";
        setMode("loading");
        return;
      case "file":
        $("fileExt").textContent = (msg.ext || "FILE").toUpperCase();
        $("fileName").textContent = name;
        $("fileInfo").textContent = msg.info ?? "";
        caption(name, msg.info);
        setMode("file");
        return;
    }

    caption(name, msg.info);
    if (document.body.dataset.mode !== msg.kind) {
      $("loadingText").textContent = "Loading…";
      setMode("loading");
    }
    const viewer = { image, audio, model }[msg.kind];
    if (!viewer) return fail(`Can't preview "${msg.kind}".`);
    const detail = await viewer.show(msg.url, token);
    if (token !== showToken || detail == null) return;
    caption(name, [detail, msg.info].filter(Boolean).join(" · "));
  } catch (e) {
    if (token !== showToken) return;
    fail(`Couldn't open ${name || "this file"}: ${e?.message || e}`);
  }
}

function onMessage(msg) {
  if (!msg || typeof msg !== "object") return;
  if (msg.type === "theme") applyTheme(msg.colors, msg.light);
  else if (msg.type === "compact") document.body.dataset.compact = String(!!msg.value);
  else if (msg.type === "show") show(msg);
}

host?.addEventListener("message", (e) => onMessage(e.data));
window.gedayShow = onMessage; // test hook (headless browser) and fallback

document.addEventListener("keydown", (e) => {
  if (e.target.tagName === "INPUT" || e.target.tagName === "SELECT") return;
  const mode = document.body.dataset.mode, k = e.key.toLowerCase();
  if (k === " ") {
    e.preventDefault();
    if (mode === "audio") audio.toggle(); else if (mode === "model") model.toggleAnim();
  } else if (mode === "model") model.key(k);
});
document.addEventListener("contextmenu", (e) => e.preventDefault());

post({ type: "ready" });
window.gedayReady = true;
