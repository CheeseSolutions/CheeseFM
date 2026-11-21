/* Kinetic lyrics on a TV or in a browser (experimental).
 *
 * The computer does the thinking (lyrics, audio analysis, the director, the layout with the real fonts) and
 * sends the song as JSON (/kinetic/<track>); this file only moves and draws it on a canvas. It is a port of
 * LocalFM.App/Kinetic/Motion.cs and LocalFM.UI.Shared/Controls/KineticRenderer.cs: keep them in step.
 * What is drawn is a function of the song's time alone. ES2017 only (webOS 5 has Chromium 68).
 *
 * How much is drawn follows the device: Full (glow), Plain (no glow), Light (no extras, every other frame),
 * Low (Light at two thirds of the resolution). It steps down when frames come slowly. The meter (red key or D)
 * shows what the device manages; the green key (or Q) cycles through the tiers by hand.
 */
(function () {
  'use strict';

  var VERSION = 1;
  // Template, CameraMove, MotionStyle, WordEffect, KeywordType, SceneExit, Texture: as the C# enums.
  var T = { Stack: 0, Punch: 1, Cascade: 2, Contrast: 3, Tilt: 4, Typewriter: 5, Split: 6, Fold: 7, Spine: 8, Pillars: 9, Title: 10, Ambient: 11 };
  var MOVE = { None: 0, PushIn: 1, PullBack: 2, PanLeft: 3, PanRight: 4 };
  var STYLE = { Snap: 0, Smooth: 1, Bounce: 2, Mechanical: 3 };
  var FX = { None: 0, Fire: 1, Frost: 2, Rain: 3, Night: 4, Float: 5, Fall: 6, Shatter: 7, Heartbeat: 8, Streak: 9, Shout: 10, Whisper: 11, Echo: 12 };
  var TYPE = { None: 0, Outline: 1, SecondFace: 2, Slant: 3, Underline: 4, Box: 5 };
  var EXIT = { Fade: 0, Twist: 1, Flip: 2, Sink: 3, Scatter: 4, Slide: 5, ZoomThrough: 6 };
  var TEX = { None: 0, Scanlines: 1, Halftone: 2, Grain: 3, Leaks: 4 };
  var BACKING = 1 << 1, ACCENT = 1 << 9;
  var TIERS = ['Full', 'Plain', 'Light', 'Low'];
  var REF = 100; // words are drawn at 100 px and scaled, as on the computer
  var DEG = Math.PI / 180;
  var EXIT_LEN = 0.2, MAX_SHAKE = 7, MOVE_LEN = 0.7, BACKDROP_STAY = 2.4;

  // The pictures, in a 100 × 100 box (KineticSymbols.cs), in the order of Symbol from Flame.
  var SYMBOLS = [
    'M50 5 C58 25 80 38 80 62 C80 82 66 95 50 95 C34 95 20 82 20 62 C20 48 28 40 34 30 C36 40 40 46 46 46 C44 32 44 18 50 5 Z',
    'M50 90 C20 68 8 50 8 33 C8 19 19 10 31 10 C39 10 46 14 50 22 C54 14 61 10 69 10 C81 10 92 19 92 33 C92 50 80 68 50 90 Z',
    'M50.0 7.0 L61.2 37.6 L93.7 38.8 L68.1 58.9 L77.0 90.2 L50.0 72.0 L23.0 90.2 L31.9 58.9 L6.3 38.8 L38.8 37.6 Z',
    'M60 8 A44 44 0 1 0 92 60 A36 36 0 1 1 60 8 Z',
    'M29 50 A21 21 0 1 0 71 50 A21 21 0 1 0 29 50 Z M79.0 46.0 L96.0 47.8 L96.0 52.2 L79.0 54.0 Z M73.3 67.7 L84.1 81.0 L81.0 84.1 L67.7 73.3 Z M54.0 79.0 L52.2 96.0 L47.8 96.0 L46.0 79.0 Z M32.3 73.3 L19.0 84.1 L15.9 81.0 L26.7 67.7 Z M21.0 54.0 L4.0 52.2 L4.0 47.8 L21.0 46.0 Z M26.7 32.3 L15.9 19.0 L19.0 15.9 L32.3 26.7 Z M46.0 21.0 L47.8 4.0 L52.2 4.0 L54.0 21.0 Z M67.7 26.7 L81.0 15.9 L84.1 19.0 L73.3 32.3 Z',
    'M50 6 C62 30 80 46 80 64 C80 82 66 94 50 94 C34 94 20 82 20 64 C20 46 38 30 50 6 Z',
    'M58 4 L22 54 L46 54 L38 96 L78 42 L54 42 Z',
    'M50 8 C26 8 12 24 12 46 C12 60 18 68 28 74 L28 90 L72 90 L72 74 C82 68 88 60 88 46 C88 24 74 8 50 8 Z M26 46 A9 9 0 1 0 44 46 A9 9 0 1 0 26 46 Z M56 46 A9 9 0 1 0 74 46 A9 9 0 1 0 56 46 Z M50 58 L44 69 L56 69 Z',
    'M10 80 L10 30 L30 52 L50 18 L70 52 L90 30 L90 80 Z',
    'M38 10 L62 10 L92 92 L8 92 Z M48.5 18 L51.5 18 L52.5 32 L47.5 32 Z M46.5 42 L53.5 42 L55 60 L45 60 Z M44 70 L56 70 L57.5 86 L42.5 86 Z',
    'M4 62 C10 40 28 28 46 34 C60 39 64 54 54 60 C48 63 42 58 45 52 C36 54 34 66 44 72 C60 80 80 70 96 50 L96 84 L4 84 Z',
    'M5 50 C25 22 75 22 95 50 C75 78 25 78 5 50 Z M36 50 A14 14 0 1 0 64 50 A14 14 0 1 0 36 50 Z',
    'M5 40 C20 28 36 30 50 48 C64 30 80 28 95 40 C82 38 68 42 58 60 L50 70 L42 60 C32 42 18 38 5 40 Z',
    'M35 24 A15 15 0 1 0 65 24 A15 15 0 1 0 35 24 Z M59.7275 41.9656 A15 15 0 1 0 89.7275 41.9656 A15 15 0 1 0 59.7275 41.9656 Z M50.2824 71.0344 A15 15 0 1 0 80.2824 71.0344 A15 15 0 1 0 50.2824 71.0344 Z M19.7176 71.0344 A15 15 0 1 0 49.7176 71.0344 A15 15 0 1 0 19.7176 71.0344 Z M10.2725 41.9656 A15 15 0 1 0 40.2725 41.9656 A15 15 0 1 0 10.2725 41.9656 Z M40 50 A10 10 0 1 0 60 50 A10 10 0 1 0 40 50 Z',
    'M10 50 A20 20 0 1 0 50 50 A20 20 0 1 0 10 50 Z M21 50 A9 9 0 1 0 39 50 A9 9 0 1 0 21 50 Z M49.4 45 L92 45 L92 66 L86 66 L86 55 L80 55 L80 68 L74 68 L74 55 L49.4 55 Z',
    'M6 50 A44 44 0 1 0 94 50 A44 44 0 1 0 6 50 Z M14 50 A36 36 0 1 0 86 50 A36 36 0 1 0 14 50 Z M48 24 L52 24 L52 49 L48 52 Z M52 49 L70 59 L68 63 L52 54 Z',
    'M5 88 L36 28 L50 52 L64 34 L95 88 Z',
    'M26 78 C12 78 6 68 6 60 C6 50 14 42 25 42 C28 28 40 20 53 22 C64 23 72 31 74 40 C86 40 94 48 94 59 C94 70 86 78 74 78 Z',
    'M50 94 L6 38 L26 10 L74 10 L94 38 Z',
    'M40 20 L84 10 L84 26 L46 34 L46 76 A14 11 0 1 1 40 66 Z'
  ];
  var symbolPaths = [];
  function symbolPath(n) {
    if (n < 1 || n > SYMBOLS.length || typeof Path2D === 'undefined') return null;
    return symbolPaths[n] || (symbolPaths[n] = new Path2D(SYMBOLS[n - 1]));
  }

  // ------------------------------------------------------------------ small maths (Motion.cs)

  function clamp(x, lo, hi) { return x < lo ? lo : x > hi ? hi : x; }
  function outCubic(x) { x = 1 - clamp(x, 0, 1); return 1 - x * x * x; }
  function outExpo(x) { return x >= 1 ? 1 : x <= 0 ? 0 : 1 - Math.pow(2, -10 * x); }
  function outBack(x) { x = clamp(x, 0, 1) - 1; var s = 1.70158; return 1 + x * x * ((s + 1) * x + s); }
  function smooth(x) { x = clamp(x, 0, 1); return x * x * (3 - 2 * x); }
  function bounce(x) {
    if (x <= 0) return 0;
    if (x >= 1) return 1;
    var n = 7.5625, d = 2.75;
    if (x < 1 / d) return n * x * x;
    if (x < 2 / d) { x -= 1.5 / d; return n * x * x + 0.75; }
    if (x < 2.5 / d) { x -= 2.25 / d; return n * x * x + 0.9375; }
    x -= 2.625 / d;
    return n * x * x + 0.984375;
  }
  /** A number from 0 up to 1, the same for the same seed and purpose. (Not the computer's numbers, but as steady.) */
  function unit(seed, purpose) {
    var h = (seed ^ Math.imul(purpose + 1, 0x9E3779B1)) >>> 0;
    h ^= h >>> 16; h = Math.imul(h, 0x85EBCA6B);
    h ^= h >>> 13; h = Math.imul(h, 0xC2B2AE35);
    h ^= h >>> 16;
    return (h >>> 0) / 4294967296;
  }

  function ease(style, x) {
    if (style === STYLE.Smooth) return smooth(x);
    if (style === STYLE.Bounce) return outBack(x);
    if (style === STYLE.Mechanical) return x > 0 ? 1 : 0;
    return outExpo(x);
  }
  function entranceLength(style, timed) {
    if (style === STYLE.Smooth) return timed ? 0.26 : 0.46;
    if (style === STYLE.Bounce) return timed ? 0.22 : 0.38;
    if (style === STYLE.Mechanical) return 0.06;
    return timed ? 0.14 : 0.32;
  }
  function exitLength(exit) {
    return exit === EXIT.Fade ? EXIT_LEN : exit === EXIT.Flip ? 0.22 : exit === EXIT.ZoomThrough ? 0.26 : 0.34;
  }

  // One pose object, reused: per-frame code makes as little garbage as it can.
  var pose = { dx: 0, dy: 0, scale: 1, rot: 0, alpha: 0, lit: 0, reveal: 1, fold: 0 };
  function setPose(dx, dy, scale, rot, alpha, lit, reveal, fold) {
    pose.dx = dx; pose.dy = dy; pose.scale = scale; pose.rot = rot; pose.alpha = alpha; pose.lit = lit;
    pose.reveal = reveal; pose.fold = fold;
    return pose;
  }
  function none() { return setPose(0, 0, 1, 0, 0, 0, 1, 0); }

  /** Motion.Pose: the word's pose at t seconds. */
  function wordPose(scene, index, t, pulse) {
    var cue = scene.w[index], p = cue.p;
    if (p.behind) return echoPose(scene, cue, t);
    if (p.aside) return swimPose(scene, cue, index, t);
    var style = scene.mo || 0, calm = !!scene.calm;
    if (calm) pulse = 0;
    var far = calm ? 0.3 : 1;
    var length = entranceLength(style, !!cue.tm);
    var begin = cue.s - length * 0.6;
    var enter = (t - begin) / length;
    var leave = smooth((scene.e - t) / EXIT_LEN);
    var lit = smooth((t - cue.s) / 0.1 + 0.5);
    var dx = 0, dy = 0, scale = 1, rotation = 0, alpha, reveal = 1, fold = 0;
    var eased = ease(style, enter), shown = style === STYLE.Mechanical ? eased : outCubic(enter * 1.4);

    switch (scene.t) {
      case T.Punch: {
        var until = index + 1 < scene.w.length ? scene.w[index + 1].s - length * 0.6 : scene.e;
        if (enter <= 0 || t >= until + 0.06) return none();
        alpha = Math.min(1, enter * 3) * smooth((until + 0.06 - t) / 0.06);
        scale = 1 + 0.45 * far * (1 - eased);
        rotation = (unit(scene.seed, index) - 0.5) * 5 * far * (1 - outCubic(enter * 0.5));
        break;
      }
      case T.Cascade:
        alpha = shown;
        dx = -(1 - eased) * p.size * 0.45;
        break;
      case T.Contrast:
        alpha = shown;
        if (p.big) scale = 0.7 + 0.3 * (style === STYLE.Mechanical ? 1 : outBack(enter));
        else dy = (1 - eased) * p.size * 0.5;
        break;
      case T.Tilt:
        alpha = Math.min(1, shown * 2);
        scale = 1 + 0.7 * far * (1 - eased);
        rotation = (unit(scene.seed, 50 + index) - 0.5) * 14 * far * (1 - eased);
        break;
      case T.Typewriter: {
        var typing = clamp((cue.e - cue.s) * 0.7, 0.05, 0.045 * cue.x.length + 0.05);
        reveal = clamp((t - (cue.s - typing * 0.5)) / typing, 0, 1);
        if (reveal <= 0) return none();
        reveal = Math.ceil(reveal * cue.x.length) / cue.x.length;
        alpha = 1;
        break;
      }
      case T.Split:
        alpha = shown;
        dy = (p.row === 0 ? -1 : 1) * (1 - eased) * p.size * 0.9 * far;
        dx = (1 - eased) * p.size * 0.3;
        break;
      case T.Fold:
        alpha = Math.min(1, shown * 1.6);
        fold = 88 * (1 - eased);
        break;
      case T.Spine:
        alpha = shown;
        dy = (1 - eased) * p.size * (p.rot !== 0 ? 0.6 * far : 0.38);
        break;
      case T.Pillars:
        alpha = shown;
        dy = (1 - eased) * p.size * 0.5 * far;
        break;
      case T.Title:
        alpha = smooth((t - cue.s) / 0.9);
        dy = (1 - outCubic((t - cue.s) / 1.2)) * p.size * 0.12;
        lit = 1;
        break;
      case T.Ambient: {
        var along = t - scene.s;
        alpha = 0.16 * smooth(along / 1.5) * smooth((scene.e - t) / 1.5);
        dy = Math.sin(along * 0.5 + index) * p.size * 0.03;
        dx = (along - (scene.e - scene.s) / 2) * p.size * 0.008 * (p.row % 2 === 0 ? 1 : -1);
        return alpha <= 0 ? none() : setPose(dx, dy, 1 + 0.03 * pulse, 0, alpha, 1, 1, 0);
      }
      default:
        alpha = shown;
        dy = (1 - eased) * p.size * 0.38;
        if (cue.tm) scale = 1 + 0.1 * (1 - eased);
    }
    if (enter <= 0 && scene.t !== T.Title) return none();

    var since = t - cue.s;
    if (!calm && cue.fx) {
      var size = p.size;
      switch (cue.fx) {
        case FX.Float:
          if (since > 0) dy -= size * (0.12 * outCubic(since / 2.5) + 0.02 * Math.sin(since * 2.2));
          break;
        case FX.Fall:
          dy = -size * 1.1 * (1 - bounce(enter * 0.7));
          alpha = Math.min(1, enter * 4);
          break;
        case FX.Heartbeat:
          if (since > 0) {
            var phase = since % 0.86;
            scale *= 1 + 0.07 * Math.exp(-phase / 0.07) + 0.05 * (phase > 0.2 ? Math.exp(-(phase - 0.2) / 0.07) : 0);
          }
          break;
        case FX.Streak:
          dx = -size * 1.6 * (1 - outExpo(enter));
          dy = 0;
          break;
        case FX.Shout:
          scale *= 1.12 + 0.22 * Math.exp(-Math.max(0, since) / 0.12);
          break;
        case FX.Whisper:
          scale *= 0.84;
          alpha *= 0.75;
          break;
      }
    }
    if (scene.ex === EXIT.Sink || scene.ex === EXIT.Scatter) {
      var gone = 1 - smooth((scene.e - t) / exitLength(scene.ex));
      if (scene.ex === EXIT.Sink) dy += gone * p.size * 0.6;
      else {
        var angle = unit(scene.seed, 300 + index) * Math.PI * 2;
        dx += Math.cos(angle) * gone * p.size * 0.7;
        dy += Math.sin(angle) * gone * p.size * 0.5;
        rotation += (unit(scene.seed, 320 + index) - 0.5) * 30 * gone;
      }
      leave = Math.min(leave, 1 - gone);
    }
    scale *= 1 + 0.035 * pulse * (0.3 + scene.i) * (0.5 + cue.em);
    scale *= 1 + 0.05 * (1 - leave);
    return setPose(dx, dy, scale, rotation, alpha * leave, lit, reveal, fold);
  }

  function echoPose(scene, cue, t) {
    var since = t - cue.s;
    if (since <= 0) return none();
    var alpha = smooth(since / 0.25) * (1 - smooth((since - 0.5) / 1.6)) * smooth((scene.e - t) / EXIT_LEN);
    return alpha <= 0 ? none() : setPose(0, 0, 1 + (scene.calm ? 0.03 : 0.1) * outCubic(since / 2), 0, alpha, 1, 1, 0);
  }

  function swimPose(scene, cue, index, t) {
    var since = t - cue.s + 0.3;
    if (since <= 0) return none();
    var below = 1 - outCubic(since / 1.2), size = cue.p.size;
    var dy = size * (scene.calm ? 0.35 : 1.1) * below, dx = 0;
    if (!scene.calm) {
      dx = size * 0.1 * Math.sin(since * 2.6 + index * 0.8) * (0.25 + below);
      dy -= size * 0.05 * Math.min(since, 4);
    }
    var alpha = 0.85 * smooth(since / 0.5) * smooth((scene.e - t) / EXIT_LEN);
    return alpha <= 0 ? none() : setPose(dx, dy, 1, 0, alpha, 1, 1, 0);
  }

  /** Motion.Transition: rotation, scale, squash, dx (of the width), alpha. */
  var move = { rot: 0, scale: 1, squash: 1, dx: 0, alpha: 1 };
  function transition(scene, t) {
    var rotation = 0, scale = 1, squash = 1, dx = 0, alpha = 1;
    var ex = scene.ex || 0, en = scene.en || 0;
    var gone = 1 - smooth((scene.e - t) / exitLength(ex));
    if (gone > 0) {
      if (ex === EXIT.Twist) { rotation = 9 * gone; scale = 1 - 0.08 * gone; alpha = 1 - gone; }
      else if (ex === EXIT.Flip) squash = 1 - gone;
      else if (ex === EXIT.Slide) { dx = -0.1 * gone; alpha = 1 - gone; }
      else if (ex === EXIT.ZoomThrough) { scale = 1 + 0.9 * gone * gone; alpha = 1 - gone; }
    }
    var coming = 1 - outCubic((t - scene.s) / exitLength(en));
    if (coming > 0) {
      if (en === EXIT.Twist) { rotation -= 9 * coming; scale *= 1 - 0.08 * coming; }
      else if (en === EXIT.Flip) squash *= 1 - coming;
      else if (en === EXIT.Slide) dx += 0.1 * coming;
      else if (en === EXIT.ZoomThrough) scale *= 1 - 0.3 * coming;
    }
    move.rot = rotation; move.scale = scale; move.squash = squash; move.dx = dx; move.alpha = alpha;
    return move;
  }

  /** Motion.Camera: [scale, dx]. */
  var camera = { scale: 1, dx: 0 };
  function cameraPose(scene, t, pulse) {
    var along = clamp((t - scene.s) / Math.max(0.5, scene.e - scene.s), 0, 1);
    var scale = scene.calm ? 1 + 0.02 * along : 1 + 0.035 * along + 0.012 * pulse * scene.i;
    if (scene.hit !== undefined && t >= scene.hit) scale *= 1 + 0.05 * Math.exp(-(t - scene.hit) / 0.3);
    camera.scale = scale; camera.dx = 0;
    var mv = scene.mv || 0;
    if (mv === MOVE.None) return camera;
    var still = 1 - outCubic((t - scene.s) / MOVE_LEN), amount = scene.calm ? 0.3 : 1;
    if (mv === MOVE.PushIn) camera.scale = scale * (1 - 0.1 * amount * still);
    else if (mv === MOVE.PullBack) camera.scale = scale * (1 + 0.12 * amount * still);
    else if (scene.calm) camera.scale = scale * (1 - 0.03 * still);
    else camera.dx = (mv === MOVE.PanLeft ? 0.06 : -0.06) * still;
    return camera;
  }

  // ------------------------------------------------------------------ the song's audio features

  function decode(b64) {
    var s = atob(b64 || ''), out = new Uint8Array(s.length);
    for (var i = 0; i < s.length; i++) out[i] = s.charCodeAt(i);
    return out;
  }
  function slow(f, curve, t) {
    var c = f[curve], x = t / f.step;
    if (!c.length) return 0;
    if (x <= 0) return c[0] / 255;
    var i = x | 0;
    if (i >= c.length - 1) return c[c.length - 1] / 255;
    var k = x - i;
    return (c[i] * (1 - k) + c[i + 1] * k) / 255;
  }
  function beatAt(f, t) {
    var b = f.beats, lo = 0, hi = b.length - 1, found = -1;
    while (lo <= hi) { var mid = (lo + hi) >> 1; if (b[mid] <= t) { found = mid; lo = mid + 1; } else hi = mid - 1; }
    return found;
  }
  function pulseAt(f, t) {
    if (!f) return 0;
    if (f.confidence >= 0.3) {
      var beat = beatAt(f, t);
      if (beat < 0) return 0;
      var since = t - f.beats[beat];
      return since > 1 ? 0 : Math.exp(-since / 0.11);
    }
    return slow(f, 'kick', t) * 0.6;
  }
  function sceneAt(scenes, t) {
    var lo = 0, hi = scenes.length - 1, found = -1;
    while (lo <= hi) { var mid = (lo + hi) >> 1; if (scenes[mid].s <= t) { found = mid; lo = mid + 1; } else hi = mid - 1; }
    return found >= 0 && t < scenes[found].e ? found : -1;
  }
  function flood(song, t) {
    for (var i = 0; i < song.floods.length; i++) {
      var s = song.floods[i][0], e = song.floods[i][1];
      if (t <= s || t >= e) continue;
      var edge = Math.min(t - s, e - t) / 0.6;
      return edge >= 1 ? 1 : edge * edge * (3 - 2 * edge);
    }
    return 0;
  }

  // ------------------------------------------------------------------ colours

  function rgb(hex) { return [parseInt(hex.substr(1, 2), 16), parseInt(hex.substr(3, 2), 16), parseInt(hex.substr(5, 2), 16)]; }
  function css(c, a) { return 'rgba(' + c[0] + ',' + c[1] + ',' + c[2] + ',' + (a < 0 ? 0 : a > 1 ? 1 : a).toFixed(3) + ')'; }
  function mix(a, b, k) { return [Math.round(a[0] + (b[0] - a[0]) * k), Math.round(a[1] + (b[1] - a[1]) * k), Math.round(a[2] + (b[2] - a[2]) * k)]; }
  var EMBER = [255, 96, 32], FLAME = [255, 196, 80], ICE = [196, 232, 255], WATER = [150, 200, 255], SPARK = [255, 210, 110], ASH = [255, 80, 30], WHITE = [255, 255, 255];

  // ------------------------------------------------------------------ fonts

  var fontState = {}; // index → 'loading' | 'ready' | 'failed'
  function loadFonts(list, urlOf) {
    if (!document.fonts || typeof FontFace === 'undefined') return Promise.resolve();
    return Promise.all(list.map(function (n) {
      if (fontState[n]) return Promise.resolve();
      fontState[n] = 'loading';
      var face = new FontFace('LfmK' + n, 'url(' + urlOf(n) + ')');
      return face.load().then(function (f) { document.fonts.add(f); fontState[n] = 'ready'; })
        .catch(function () { fontState[n] = 'failed'; });
    }));
  }
  function fontCss(n) { return REF + 'px LfmK' + n + ', LfmK6, sans-serif'; }

  // ------------------------------------------------------------------ the stage

  /**
   * A stage on a canvas. opts: canvas, audio, url(path) → an address with the device's token, offsetMs(),
   * calm(), meter (an element for the readout, or null).
   */
  function Stage(opts) {
    this.o = opts;
    this.canvas = opts.canvas;
    this.ctx = this.canvas.getContext('2d', { alpha: true });
    this.song = null;
    this.pending = null;
    this.trackId = null;
    this.running = false;
    this.tier = 0;
    this.forced = -1;
    this.slowFrames = 0;
    this.skip = false;
    this.last = 0;
    this.width = 0;
    this.height = 0;
    this.res = 1;
    this.frames = 0;
    this.w = 1920;
    this.h = 1080;
    this.laidOut = null;
    this.glows = [];
    this.clockCt = -1;
    this.clockWall = 0;
    this.clockLast = 0;
    this.stats = { frames: 0, drawMs: 0, worst: 0, since: 0, fps: 0, avg: 0, max: 0 };
    this.washKey = '';
    this.wash = null;
    this.pools = {};
    this.tileKey = '';
    this.tile = null;
    this.poll = 0;
    var self = this;
    this.frame = function (now) { self.tick(now); };
  }

  Stage.prototype.load = function (trackId) {
    var self = this;
    this.trackId = trackId;
    clearTimeout(this.poll);
    this.measure();
    var url = this.o.url('/kinetic/' + encodeURIComponent(trackId) + '?w=' + Math.round(this.width) + '&h=' + Math.round(this.height) +
      (this.o.calm() ? '&calm=1' : ''));
    fetch(url).then(function (r) { if (!r.ok) throw new Error('HTTP ' + r.status); return r.json(); }).then(function (song) {
      if (self.trackId !== trackId || !self.running) return;
      if (song.v !== VERSION) throw new Error('This LocalFM sends another version of the stage.');
      prepare(song);
      return loadFonts(song.fonts, function (n) { return self.o.url('/kfont/' + n + '.ttf'); }).then(function () {
        if (self.trackId !== trackId || !self.running) return;
        // New timing for the song on stage (its analysis finished): it takes over between two lines.
        if (self.song && self.song.trackId === trackId) self.pending = song; else self.show(song);
        song.trackId = trackId;
        if (self.o.onSong) self.o.onSong(song);
        if (song.pending) self.poll = setTimeout(function () { if (self.running && self.trackId === trackId) self.load(trackId); }, 4000);
      });
    }).catch(function (e) {
      if (self.o.onSong) self.o.onSong({ status: 'The moving lyrics could not be loaded: ' + (e && e.message ? e.message : 'connection lost'), scenes: [] });
    });
  };

  /** The JSON as the stage reads it: placements as fields, colours as numbers, curves as bytes. */
  function prepare(song) {
    song.ink = rgb(song.palette.ink);
    song.primary = rgb(song.palette.primary);
    song.secondary = rgb(song.palette.secondary);
    song.washColour = rgb(song.palette.wash);
    if (song.features) {
      song.features.rms = decode(song.features.rms);
      song.features.kick = decode(song.features.kick);
    }
    song.scenes.forEach(function (sc) {
      sc.w.forEach(function (w) {
        var p = w.p;
        w.p = { x: p[0], baseline: p[1], size: p[2], width: p[3], font: p[4], row: p[5], big: !!p[6], rot: p[7], behind: !!p[8], aside: !!p[9] };
        if (w.tint) w.tint = rgb(w.tint);
      });
    });
  }

  Stage.prototype.show = function (song) {
    if (!this.song || this.song.trackId !== song.trackId) { this.tier = this.forced >= 0 ? this.forced : 0; this.slowFrames = 0; }
    this.song = song;
    this.pending = null;
    this.laidOut = null;
    this.glows = [];
  };

  Stage.prototype.start = function () {
    if (this.running) return;
    this.running = true;
    this.last = 0;
    requestAnimationFrame(this.frame);
  };
  Stage.prototype.stop = function () {
    this.running = false;
    clearTimeout(this.poll);
    this.glows = [];
  };

  /** The stage's size in CSS pixels, and the canvas's own pixels for the tier. */
  Stage.prototype.measure = function () {
    var r = this.canvas.getBoundingClientRect();
    this.width = Math.max(50, r.width);
    this.height = Math.max(50, r.height);
    var res = Math.min(window.devicePixelRatio || 1, 1) * (this.tier >= 3 ? 2 / 3 : 1);
    var w = Math.round(this.width * res), h = Math.round(this.height * res);
    if (this.canvas.width !== w || this.canvas.height !== h) { this.canvas.width = w; this.canvas.height = h; }
    this.res = res;
  };

  /** What is being heard: the audio's time, carried on between its updates (some TVs move it only a few times a second). */
  Stage.prototype.now = function () {
    var a = this.o.audio, ct = a.currentTime, wall = performance.now();
    if (ct !== this.clockCt) { this.clockCt = ct; this.clockWall = wall; }
    var t = ct;
    if (!a.paused) t = ct + Math.min(0.5, (wall - this.clockWall) / 1000);
    // Never a small step back when the audio's own time catches up; a seek is a big one.
    if (t < this.clockLast && this.clockLast - t < 0.12 && !a.paused) t = this.clockLast;
    this.clockLast = t;
    return t - this.o.offsetMs() / 1000;
  };

  Stage.prototype.setTier = function (tier) {
    this.tier = tier;
    this.glows = [];
    this.laidOut = null;
    this.measure();
  };

  /** By hand: auto, Full, Plain, Light, Low, auto… */
  Stage.prototype.cycleTier = function () {
    this.forced = this.forced >= TIERS.length - 1 ? -1 : this.forced + 1;
    this.setTier(this.forced >= 0 ? this.forced : 0);
    this.slowFrames = 0;
  };

  Stage.prototype.tick = function (now) {
    if (!this.running) return;
    if (!document.body.contains(this.canvas)) { this.stop(); return; }
    requestAnimationFrame(this.frame);
    this.skip = this.tier >= 2 && !this.skip;
    if (this.skip) return;
    if (this.last) {
      var took = now - this.last;
      // Well under 30 frames a second for a while: one tier down, then see whether that was enough.
      this.slowFrames = took > 40 && took < 500 ? this.slowFrames + 1 : Math.max(0, this.slowFrames - 1);
      if (this.slowFrames > 20 && this.forced < 0 && this.tier < TIERS.length - 1) { this.setTier(this.tier + 1); this.slowFrames = 0; }
      var s = this.stats;
      s.frames++;
      s.worst = Math.max(s.worst, took);
    }
    this.last = now;
    var began = performance.now();
    // Reading the element's size costs a layout: once a second is enough to follow a resized window.
    if (++this.frames % 60 === 1) this.measure();
    this.draw();
    this.count(performance.now() - began, now);
  };

  Stage.prototype.count = function (ms, now) {
    var s = this.stats;
    s.drawMs += ms;
    s.max = Math.max(s.max, ms);
    if (!s.since) s.since = now;
    if (now - s.since < 1000 || !this.o.meter) return;
    var secs = (now - s.since) / 1000;
    var fps = s.frames / secs, avg = s.frames ? s.drawMs / s.frames : 0;
    var song = this.song, sc = song ? sceneAt(song.scenes, this.now()) : -1;
    var names = ['Stack', 'Punch', 'Cascade', 'Contrast', 'Tilt', 'Typewriter', 'Split', 'Fold', 'Spine', 'Pillars', 'Title', 'Ambient'];
    this.o.meter.textContent = fps.toFixed(0) + ' fps · draw ' + avg.toFixed(1) + ' ms (worst ' + s.max.toFixed(0) + ') · gap ' +
      s.worst.toFixed(0) + ' ms · ' + TIERS[this.tier] + (this.forced >= 0 ? ' (fixed)' : '') + ' · ' + this.canvas.width + '×' +
      this.canvas.height + (song ? ' · ' + song.style.name + (sc >= 0 ? ', ' + names[song.scenes[sc].t] : '') +
      (song.features ? ', ' + song.features.bpm + ' bpm' : song.pending ? ', analysing…' : ', no analysis') : '');
    s.frames = 0; s.drawMs = 0; s.worst = 0; s.max = 0; s.since = now;
  };

  Stage.prototype.draw = function () {
    var ctx = this.ctx, song = this.song;
    ctx.setTransform(1, 0, 0, 1, 0, 0);
    ctx.clearRect(0, 0, this.canvas.width, this.canvas.height);
    if (!song) return;
    // Drawn in the stage the computer laid out for, stretched to this one (they differ only after a resize).
    this.w = song.w;
    this.h = song.h;
    ctx.setTransform(this.res * this.width / song.w, 0, 0, this.res * this.height / song.h, 0, 0);
    var t = this.now();
    var index = sceneAt(song.scenes, t);
    if (this.pending && (index < 0 || song.scenes[index] !== this.laidOut)) {
      this.show(this.pending);
      song = this.song;
      index = sceneAt(song.scenes, t);
    }
    var f = song.features;
    var pulse = f ? pulseAt(f, t) : 0, level = f ? slow(f, 'rms', t) : 0.3;
    this.drawWash(song.washColour, (0.10 + 0.30 * level + (song.calm ? 0 : 0.07 * pulse)));
    this.drawBackdrop(song, index >= 0 ? song.scenes[index] : null, t);
    if (index >= 0) {
      var scene = song.scenes[index];
      if (scene !== this.laidOut) this.layOut(song, scene);
      this.drawScene(song, scene, t, pulse);
    }
    ctx.globalAlpha = 1;
  };

  Stage.prototype.drawWash = function (colour, strength) {
    var ctx = this.ctx, w = this.w, h = this.h;
    var key = w + 'x' + h + colour.join();
    if (key !== this.washKey) {
      this.washKey = key;
      var g = ctx.createRadialGradient(w / 2, h * 0.48, 0, w / 2, h * 0.48, Math.max(w, h) * 0.62);
      g.addColorStop(0, css(colour, 1));
      g.addColorStop(1, css(colour, 0));
      this.wash = g;
    }
    ctx.globalAlpha = clamp(strength, 0, 1);
    ctx.fillStyle = this.wash;
    ctx.fillRect(0, 0, w, h);
    ctx.globalAlpha = 1;
  };

  /** A round patch of light one unit across, white to clear, in a colour. */
  Stage.prototype.pool = function (colour) {
    var key = colour.join();
    if (this.pools[key]) return this.pools[key];
    var g = this.ctx.createRadialGradient(0, 0, 0, 0, 0, 0.5);
    g.addColorStop(0, css(colour, 1));
    g.addColorStop(1, css(colour, 0));
    return (this.pools[key] = g);
  };

  Stage.prototype.drawBackdrop = function (song, scene, t) {
    var ctx = this.ctx, w = this.w, h = this.h, style = song.style, accent = song.primary;
    var fl = flood(song, t);
    if (fl > 0) {
      ctx.globalAlpha = (song.calm ? 0.05 : 0.09) * fl;
      ctx.fillStyle = css(accent, 1);
      ctx.fillRect(0, 0, w, h);
      ctx.globalAlpha = 1;
      if (scene && scene.bd) {
        var along = t - scene.s, leaves = Math.min(scene.e, scene.s + BACKDROP_STAY);
        var shown = smooth(along / 0.35) * smooth((leaves - t) / 0.9);
        var grown = song.calm ? 0.76 : 0.7 + 0.08 * Math.min(1, along / BACKDROP_STAY);
        this.drawSymbol(scene.bd, style.symbols, w / 2, h * 0.47, Math.min(w, h) * grown, accent, 0.12 * shown);
      }
      if (style.rings && !song.calm && this.tier < 2 && song.features && song.features.confidence >= 0.3 && song.features.beats.length > 8) {
        var f = song.features, beat = beatAt(f, t);
        if (beat >= 0) {
          var bar = beat - (((beat - f.downbeat) % 4) + 4) % 4;
          if (bar >= 0 && bar + 4 < f.beats.length) {
            var k = (t - f.beats[bar]) / (f.beats[bar + 4] - f.beats[bar]);
            ctx.strokeStyle = css(accent, 0.12 * (1 - k) * fl);
            ctx.lineWidth = 2 + 4 * (1 - k);
            ctx.beginPath();
            ctx.arc(w / 2, h * 0.47, Math.max(1, outCubic(k) * Math.max(w, h) * 0.55), 0, Math.PI * 2);
            ctx.stroke();
          }
        }
      }
    }
    // Textures cost a full-screen fill: the lighter tiers leave them out.
    if (this.tier >= 2) return;
    if (style.texture === TEX.Leaks) {
      var pool = this.pool(song.secondary);
      ctx.fillStyle = pool;
      ctx.globalAlpha = 0.13;
      for (var i = 0; i < 2; i++) {
        var drift = song.calm ? 0 : t * (0.05 + 0.02 * i);
        var x = w * (0.25 + 0.5 * i + 0.12 * Math.sin(drift + i * 2)), y = h * (0.3 + 0.4 * i + 0.1 * Math.cos(drift * 1.3 + i));
        var size = Math.max(w, h) * 0.9;
        ctx.save();
        ctx.translate(x, y);
        ctx.scale(size, size);
        ctx.fillRect(-0.5, -0.5, 1, 1);
        ctx.restore();
      }
      ctx.globalAlpha = 1;
    } else if (style.texture !== TEX.None) {
      var pattern = this.texture(style.texture, song.ink);
      if (pattern) {
        ctx.globalAlpha = style.texture === TEX.Scanlines ? 0.07 : style.texture === TEX.Halftone ? 0.06 : 0.09;
        ctx.fillStyle = pattern;
        ctx.fillRect(0, 0, w, h);
        ctx.globalAlpha = 1;
      }
    }
  };

  /** The small tile a texture repeats, in the ink's colour. */
  Stage.prototype.texture = function (kind, ink) {
    var key = kind + ':' + ink.join();
    if (key === this.tileKey) return this.tile;
    this.tileKey = key;
    var size = kind === TEX.Scanlines ? 4 : kind === TEX.Halftone ? 9 : 128;
    var c = document.createElement('canvas');
    c.width = kind === TEX.Scanlines ? 1 : size;
    c.height = size;
    var g = c.getContext('2d'), img = g.createImageData(c.width, c.height), d = img.data;
    var seed = 0x5EED;
    for (var y = 0; y < c.height; y++) {
      for (var x = 0; x < c.width; x++) {
        var a;
        if (kind === TEX.Scanlines) a = y === 0 ? 255 : 0;
        else if (kind === TEX.Halftone) a = 255 * clamp(2.1 - Math.sqrt((x - 4) * (x - 4) + (y - 4) * (y - 4)), 0, 1);
        else { seed = (Math.imul(seed ^ (seed >>> 15), 0x2C1B3C6D) + 0x6D2B79F5) >>> 0; a = (seed >>> 20) & 0xFF; }
        var o = (y * c.width + x) * 4;
        d[o] = ink[0]; d[o + 1] = ink[1]; d[o + 2] = ink[2]; d[o + 3] = a;
      }
    }
    g.putImageData(img, 0, 0);
    return (this.tile = this.ctx.createPattern(c, 'repeat'));
  };

  Stage.prototype.drawSymbol = function (symbol, style, x, y, size, colour, alpha) {
    var path = symbolPath(symbol);
    if (alpha <= 0.004 || !path) return;
    var ctx = this.ctx;
    ctx.save();
    ctx.translate(x - size / 2, y - size / 2);
    ctx.scale(size / 100, size / 100);
    ctx.globalAlpha = clamp(alpha, 0, 1);
    if (style === 0) { ctx.fillStyle = css(colour, 1); ctx.fill(path, 'evenodd'); }
    else { ctx.strokeStyle = css(colour, 1); ctx.lineWidth = 3.2; ctx.lineJoin = 'round'; ctx.lineCap = 'round'; ctx.stroke(path); }
    ctx.restore();
  };

  /** Once per scene: each word's width as the browser sets it (to stretch it to the computer's), the night word,
   * and the glow pictures. */
  Stage.prototype.layOut = function (song, scene) {
    this.laidOut = scene;
    this.night = -1;
    var ctx = this.ctx;
    for (var i = 0; i < scene.w.length; i++) {
      var cue = scene.w[i], p = cue.p;
      if (cue.fx === FX.Night) this.night = i;
      if (p.size <= 0) continue;
      ctx.font = fontCss(p.font);
      var measured = ctx.measureText(cue.x).width;
      cue.refWidth = p.width * REF / p.size;
      cue.stretch = measured > 0 ? cue.refWidth / measured : 1;
      if (Math.abs(cue.stretch - 1) < 0.01) cue.stretch = 1;
    }
    this.glows = [];
    if (scene.g === false || this.tier !== 0) return;
    var accent = scene.c ? song.secondary : song.primary;
    for (var k = 0; k < scene.w.length; k++) {
      var w = scene.w[k];
      if (!(w.f & ACCENT) || w.p.size <= 0 || w.p.behind) continue;
      var black = w.tint && w.tint[0] + w.tint[1] + w.tint[2] < 60;
      var colour = black ? song.ink : w.fx === FX.Fire ? FLAME : w.tint ? w.tint : accent;
      this.glows[k] = this.makeGlow(w, colour);
    }
  };

  /** A blurred copy of a word in its glow colour, drawn small once (a blur has no detail) and stretched each frame. */
  Stage.prototype.makeGlow = function (cue, colour) {
    var blur = 9, margin = blur * 3, detail = Math.min(cue.p.size / REF, 1 / 3);
    var left = -margin, top = -REF - margin, width = cue.refWidth + 2 * margin, height = REF * 1.3 + 2 * margin;
    var c = document.createElement('canvas');
    c.width = Math.max(1, Math.ceil(width * detail));
    c.height = Math.max(1, Math.ceil(height * detail));
    if (c.width > 2048 || c.height > 2048) return null;
    var g = c.getContext('2d');
    g.scale(detail, detail);
    g.translate(-left, -top);
    g.font = fontCss(cue.p.font);
    // The blur comes from the shadow of text drawn off the picture: works on every engine, filter or not.
    g.shadowColor = css(colour, 1);
    g.shadowBlur = blur * 2 * detail;
    g.shadowOffsetX = 10000 * detail;
    g.fillStyle = '#000';
    g.scale(cue.stretch, 1);
    g.fillText(cue.x, -10000, 0);
    return { img: c, x: left, y: top, w: c.width / detail, h: c.height / detail };
  };

  Stage.prototype.drawScene = function (song, scene, t, pulse) {
    var ctx = this.ctx, w = this.w, h = this.h;
    var ink = song.ink, accent = scene.c ? song.secondary : song.primary;
    var cam = cameraPose(scene, t, pulse);
    var camScale = cam.scale, camDx = cam.dx;
    var mv = transition(scene, t);
    var shakeX = 0, shakeY = 0, f = song.features;
    if (scene.sh > 0 && pulse > 0.25 && f) {
      var beat = beatAt(f, t);
      if (beat >= 0) {
        var angle = unit(scene.seed, 200 + beat) * Math.PI * 2;
        var reach = MAX_SHAKE * w / 1000 * Math.min(1, scene.sh) * (pulse - 0.25) / 0.75;
        shakeX = Math.cos(angle) * reach; shakeY = Math.sin(angle) * reach;
      }
    }
    var opacity = mv.alpha;
    if (opacity <= 0.004 || mv.squash <= 0.01) return;
    var rich = !scene.calm && this.tier < 2;

    ctx.save();
    ctx.translate(w / 2 + shakeX + (camDx + mv.dx) * w, h / 2 + shakeY);
    if (mv.rot) ctx.rotate(mv.rot * DEG);
    var s = camScale * mv.scale;
    ctx.scale(s, s * mv.squash);
    if (scene.a) ctx.rotate(scene.a * DEG);
    ctx.translate(-w / 2, -h / 2);

    this.side = Math.min(w, h);
    this.nightLevel = 0;
    if (this.night >= 0) this.drawNight(song, scene, t, opacity);
    var i;
    for (i = 0; i < scene.w.length; i++) if (scene.w[i].p.behind) this.drawWord(song, scene, i, t, pulse, ink, accent, opacity, rich);
    for (i = 0; i < scene.w.length; i++) if (!scene.w[i].p.behind) this.drawWord(song, scene, i, t, pulse, ink, accent, opacity, rich);
    ctx.restore();
  };

  Stage.prototype.box = function (song, p) {
    var cap = song.caps[p.font] || 0.7;
    var hw = p.width / 2, hh = p.size * cap / 2, cx = p.x + hw, cy = p.baseline - hh;
    var a = p.rot * DEG, cos = Math.abs(Math.cos(a)), sin = Math.abs(Math.sin(a));
    var rx = cos * hw + sin * hh, ry = sin * hw + cos * hh;
    return { l: cx - rx, t: cy - ry, r: cx + rx, b: cy + ry };
  };

  Stage.prototype.drawNight = function (song, scene, t, opacity) {
    var cue = scene.w[this.night], p = cue.p, since = t - cue.s;
    if (since <= 0 || p.size <= 0) return;
    this.nightLevel = clamp(since / 0.5, 0, 1) * clamp((scene.e - t) / 0.3, 0, 1);
    var b = this.box(song, p), ctx = this.ctx;
    ctx.save();
    ctx.translate((b.l + b.r) / 2, (b.t + b.b) / 2);
    var size = Math.max(b.r - b.l, b.b - b.t) * 2.4;
    ctx.scale(size, size);
    ctx.globalAlpha = 0.26 * this.nightLevel * opacity;
    ctx.fillStyle = this.pool(WHITE);
    ctx.fillRect(-0.5, -0.5, 1, 1);
    ctx.restore();
  };

  /** The word's text at the origin, stretched to the computer's width. */
  Stage.prototype.text = function (cue, x, y, stroke) {
    var ctx = this.ctx;
    if (cue.stretch !== 1) { ctx.save(); ctx.scale(cue.stretch, 1); x /= cue.stretch; }
    if (stroke) ctx.strokeText(cue.x, x, y); else ctx.fillText(cue.x, x, y);
    if (cue.stretch !== 1) ctx.restore();
  };

  Stage.prototype.drawWord = function (song, scene, i, t, pulse, ink, accent, opacity, rich) {
    var ctx = this.ctx, cue = scene.w[i], p = cue.p;
    if (p.size <= 0 || cue.refWidth === undefined) return;
    var ps = wordPose(scene, i, t, pulse);
    var alpha = ps.alpha * opacity;
    if (alpha <= 0.004) return;
    var dx = ps.dx, dy = ps.dy, pscale = ps.scale, prot = ps.rot, lit = ps.lit, reveal = ps.reveal, fold = ps.fold;
    var accented = (cue.f & ACCENT) !== 0, quiet = (cue.f & BACKING) !== 0;
    var since = t - cue.s;
    var seed = (scene.seed + i * 977) >>> 0;
    var cap = song.caps[p.font] || 0.7, capH = REF * cap, wordW = cue.refWidth;
    var cx = p.x + p.width / 2 + dx, cy = p.baseline - p.size * cap / 2 + dy;
    var symbols = song.style.symbols;

    var sym = scene.sym;
    if (sym && sym[0] === i && lit > 0.02 && cue.sy) {
      if (sym[1]) this.drawSymbol(cue.sy, symbols, cx + sym[2], cy + sym[3], sym[4] * (scene.calm ? 1 : 0.6 + 0.4 * outBack(Math.max(0, since) / 0.35)), accent, 0.85 * alpha * lit);
      else this.drawSymbol(cue.sy, symbols, cx, cy, Math.min(p.size * cap * 2.6, this.side * 0.42) * (0.9 + 0.1 * lit), accent, 0.2 * alpha * lit);
    }

    ctx.save();
    ctx.translate(cx, cy);
    if (p.rot + prot !== 0) ctx.rotate((p.rot + prot) * DEG);
    var k = pscale * p.size / REF;
    ctx.scale(k, k);
    if (fold) {
      // Tipped back about its top edge (the computer draws it in perspective; here it is only foreshortened).
      ctx.translate(0, -capH / 2);
      ctx.scale(1 - 0.12 * Math.sin(fold * DEG), Math.max(0.02, Math.cos(fold * DEG)));
      ctx.translate(0, capH / 2);
    }
    ctx.translate(-wordW / 2, capH / 2);
    ctx.font = fontCss(p.font);

    if (p.behind) {
      ctx.lineWidth = REF * 0.016;
      for (var e = 0; e <= (rich ? 2 : 0); e++) {
        var spread = 1 + 0.05 * e * Math.min(1, Math.max(0, since) / 1.2);
        ctx.save();
        ctx.translate(wordW / 2, -capH / 2);
        ctx.scale(spread, spread);
        ctx.translate(-wordW / 2, capH / 2);
        ctx.strokeStyle = css(ink, alpha * 0.34 / (e * 1.5 + 1));
        this.text(cue, 0, 0, true);
        ctx.restore();
      }
      ctx.restore();
      return;
    }

    var sung = accented ? accent : ink;
    if (cue.tint) sung = cue.tint;
    var black = cue.tint && cue.tint[0] + cue.tint[1] + cue.tint[2] < 60;
    if (cue.fx === FX.Fire) sung = mix(EMBER, FLAME, scene.calm ? 0.5 : 0.5 + 0.5 * Math.sin(t * 13 + 2 * Math.sin(t * 7.3)));
    else if (cue.fx === FX.Frost) sung = ICE;
    else if (cue.fx === FX.Rain) sung = mix(sung, WATER, 0.5);
    var level = (quiet ? 0.55 : 1) * (0.4 + 0.6 * lit);
    if (i !== this.night) level *= 1 - 0.6 * this.nightLevel;
    var colour = mix(ink, sung, lit);
    var fillA = alpha * level;
    ctx.fillStyle = css(colour, fillA);

    if (cue.ty === TYPE.Slant || p.aside) ctx.transform(1, 0, -0.2, 1, 0, 0);
    if (black && lit > 0.02 && reveal >= 1) {
      ctx.strokeStyle = css(ink, alpha * lit);
      ctx.lineWidth = REF * 0.03;
      this.text(cue, 0, 0, true);
    }
    if (cue.ty === TYPE.Underline && lit > 0.02) {
      ctx.fillStyle = css(accent, alpha);
      ctx.fillRect(0, REF * 0.065, wordW * outCubic(lit), REF * 0.05);
      ctx.fillStyle = css(colour, fillA);
    } else if (cue.ty === TYPE.Box && lit > 0.02) {
      var pad = REF * 0.085;
      ctx.strokeStyle = css(accent, alpha * lit);
      ctx.lineWidth = REF * 0.026;
      ctx.strokeRect(-pad, -capH - pad, wordW + 2 * pad, capH + 2 * pad);
    }

    if (rich && since > 0) {
      if (cue.fx === FX.Streak && since < 0.55) {
        var gone = since / 0.55, len = wordW * 0.7, head = wordW * (1.2 - 1.9 * gone);
        ctx.strokeStyle = css(colour, alpha * 0.7 * Math.sin(gone * Math.PI));
        ctx.lineWidth = REF * 0.028;
        ctx.beginPath();
        ctx.moveTo(head, -capH - REF * 0.09); ctx.lineTo(head + len, -capH - REF * 0.09);
        ctx.moveTo(head + wordW * 0.15, REF * 0.09); ctx.lineTo(head + wordW * 0.15 + len, REF * 0.09);
        ctx.stroke();
      } else if (cue.fx === FX.Echo && since < 0.8) {
        var left = since / 0.8;
        for (var c = 2; c >= 1; c--) {
          ctx.fillStyle = css(colour, fillA * 0.4 * (1 - left) / c);
          this.text(cue, -REF * 0.16 * c * (0.4 + 0.6 * left), -REF * 0.09 * c * (0.4 + 0.6 * left));
        }
        ctx.fillStyle = css(colour, fillA);
      }
    }

    if (reveal < 1) {
      var typed = wordW * reveal;
      ctx.fillRect(typed + REF * 0.06, -capH, REF * 0.09, capH);
      ctx.beginPath();
      ctx.rect(-REF, -REF * 1.5, typed + REF, REF * 2.5);
      ctx.clip();
    } else if (lit > 0.05 && !fold && this.glows[i]) {
      var gl = this.glows[i];
      ctx.globalAlpha = clamp(110 / 255 * alpha * lit, 0, 1);
      ctx.drawImage(gl.img, gl.x, gl.y, gl.w, gl.h);
      ctx.globalAlpha = 1;
    }

    if (cue.fx === FX.Shatter && since > 0.12 && !scene.calm) {
      var apart = outCubic((since - 0.12) / 0.6) * REF * 0.05;
      for (var half = -1; half <= 1; half += 2) {
        ctx.save();
        rotateAbout(ctx, -14, wordW / 2, -capH / 2);
        ctx.beginPath();
        if (half < 0) ctx.rect(-REF, -REF * 3, wordW + 2 * REF, REF * 3 - capH / 2);
        else ctx.rect(-REF, -capH / 2, wordW + 2 * REF, REF * 3 + capH / 2);
        ctx.clip();
        rotateAbout(ctx, 14 + half * apart * 0.2, wordW / 2, -capH / 2);
        this.text(cue, half * apart * 0.6, half * apart);
        ctx.restore();
      }
    } else if (cue.ty === TYPE.Outline && lit < 0.98) {
      ctx.strokeStyle = css(ink, alpha * 0.85 * (1 - lit));
      ctx.lineWidth = REF * 0.028;
      this.text(cue, 0, 0, true);
      ctx.fillStyle = css(colour, fillA * lit);
      this.text(cue, 0, 0);
    } else this.text(cue, 0, 0);

    if (cue.fx === FX.Frost && since > 0.15 && since < 0.95 && !scene.calm) {
      var along = (since - 0.15) / 0.8, gx = -REF * 0.4 + (wordW + REF * 0.8) * along;
      ctx.save();
      ctx.transform(1, 0, -0.5, 1, 0, 0);
      ctx.beginPath();
      ctx.rect(gx, -REF * 2, REF * 0.22, REF * 3);
      ctx.clip();
      ctx.transform(1, 0, 0.5, 1, 0, 0);
      ctx.fillStyle = css(WHITE, alpha * Math.sin(along * Math.PI));
      this.text(cue, 0, 0);
      ctx.restore();
    }

    if (rich && since > 0 && lit > 0.05 && (cue.fx === FX.Fire || cue.fx === FX.Rain) && reveal >= 1) {
      var fire = cue.fx === FX.Fire, onSide = Math.abs(p.rot) > 45;
      var bw = onSide ? capH : wordW, bh = onSide ? wordW : capH;
      ctx.translate(wordW / 2, -capH / 2);
      if (p.rot + prot !== 0) ctx.rotate(-(p.rot + prot) * DEG);
      for (var n = 0; n < (fire ? 12 : 8); n++) {
        var life = (since * (fire ? 0.8 : 1.1) + unit(seed, 16 + n)) % 1;
        var x = bw * (unit(seed, 40 + n) - 0.5), fade = (1 - life) * Math.min(1, since * 3);
        if (fire) {
          x += Math.sin(life * 6 + n) * REF * 0.07;
          var y = bh * (0.5 - unit(seed, 60 + n)) - REF * 0.9 * life;
          ctx.fillStyle = css(mix(SPARK, ASH, life), alpha * 0.85 * fade);
          ctx.beginPath();
          ctx.arc(x, y, REF * (0.018 + 0.03 * (1 - life)), 0, Math.PI * 2);
          ctx.fill();
        } else {
          ctx.fillStyle = css(WATER, alpha * 0.7 * fade);
          ctx.fillRect(x, bh / 2 + REF * (0.08 + 0.9 * life * life), REF * 0.025, REF * 0.11);
        }
      }
    }
    ctx.restore();
  };

  function rotateAbout(ctx, deg, x, y) {
    ctx.translate(x, y);
    ctx.rotate(deg * DEG);
    ctx.translate(-x, -y);
  }

  window.KineticStage = Stage;
})();
