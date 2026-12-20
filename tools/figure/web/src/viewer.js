// The page that shows the exercise figure (spec 22, D6 / R7).
//
// It runs inside the app's HybridWebView and also on its own in a browser, which is how it is
// developed and screenshotted. Everything it needs sits next to it in the app package; it never
// asks the network for anything, and index.html's content policy would refuse it if it tried.
//
// The host talks to it through `window.figure` (plain function calls, strings and numbers only)
// and hears back through raw messages:
//   "ready"         the calls below are heard from now on
//   "shown"         the first frame in the host's colours has been drawn: safe to show the page
//   "failed:<why>"  no WebGL, or the model did not load
//   "picture:<exercise>:<base64 PNG>", then "pictures"   what shoot() was asked for
//   "film:<exercise>:<frames>:<milliseconds>:<poster>:<base64 JPEG>", then "pictures"
//                   what film() was asked for: the frames side by side in one picture
//
// Standalone query parameters, for development only:
//   ?exercise=plank  ?theme=dark|pink (the background only)  ?figure=a|b
//   ?freeze=0.44 (clip position, paused)  ?mirror=1 (the second side)
//   ?skin=8D5A3B  ?hair=D9B36B  ?shirt=C26D53  ?shorts=FFFFFF  ?accent=22282C
//   ?yaw=90&pitch=10  ?debug=1 (frame-rate readout)
//   ?shoot=squat,plank&pixels=168&tile=E9E7E1 (the list pictures, laid over the page to look at)

import {
  AnimationMixer,
  Box3,
  Color,
  CylinderGeometry,
  DirectionalLight,
  DoubleSide,
  Group,
  HemisphereLight,
  LoopRepeat,
  MathUtils,
  Matrix4,
  Mesh,
  MeshStandardMaterial,
  PCFSoftShadowMap,
  PerspectiveCamera,
  PlaneGeometry,
  Scene,
  ShadowMaterial,
  Vector2,
  Vector3,
  WebGLRenderer,
} from 'three';
import { GLTFLoader } from 'three/addons/loaders/GLTFLoader.js';

const query = new URLSearchParams(location.search);

// Stand-ins for what the figure stands on in the app's three themes. The figure itself looks the
// same on all of them (spec 22, D17): a theme is a background here and nothing else. In the app
// the real colour arrives through setColors().
const BACKGROUNDS = { light: '#E9E7E1', dark: '#22282C', pink: '#FFF0F5' };

// How each named surface of the model takes the light.
const SURFACES = {
  skin: { roughness: 0.62 },
  hair: { roughness: 0.82 },
  eye: { roughness: 0.3 },
  iris: { roughness: 0.25 },
  shirt: { roughness: 0.95 },
  shorts: { roughness: 0.95 },
  accent: { roughness: 0.9 },
};
// What the host may paint, because a person may choose it. A colour it leaves empty stays the
// figure's own, which comes with the model; the eyes are always the model's.
const PAINTED = ['skin', 'hair', 'shirt', 'shorts', 'accent'];

// Where the camera stands for each exercise: yaw 0 is the front, 90 the figure's left side.
// Temporary home: these are the cameras the workout catalogue names (workout-catalog.json), and
// the host will send them with the exercise.
const FLOOR = { yaw: 58, pitch: 13 };
const VIEWS = {
  default: { yaw: 30, pitch: 10 },
  'jumping-jacks': { yaw: 20, pitch: 10 },
  'forward-lunges': { yaw: 58, pitch: 10 },
  plank: FLOOR,
  'side-plank': { yaw: 20, pitch: 13 },
  'push-up': FLOOR,
  'knee-push-up': FLOOR,
  'push-up-rotation': FLOOR,
  'mountain-climbers': FLOOR,
  'glute-bridge': FLOOR,
  crunches: FLOOR,
  'floor-dips': FLOOR,
  'bird-dog': FLOOR,
  'leg-raises': FLOOR,
  'reverse-lunges': { yaw: 58, pitch: 10 },
  'side-lunges': { yaw: 20, pitch: 10 },
  'calf-raises': { yaw: 58, pitch: 10 },
  'arm-circles': { yaw: 45, pitch: 10 },   // from 20 the circles are seen edge on and read as flapping
  'torso-twists': { yaw: 0, pitch: 10 },            // from the front: a turn to either side reads the same
  'hip-circles': { yaw: 20, pitch: 10 },
  superman: FLOOR,
  'plank-shoulder-taps': FLOOR,
  'dead-bug': FLOOR,
  'bicycle-crunches': FLOOR,
  'burpee-no-push-up': FLOOR,
  'split-squat-jumps': { yaw: 58, pitch: 10 },
  'wide-push-up': { yaw: 32, pitch: 13 },   // from the side it is an ordinary push-up: how wide the hands are shows from the front
  'dive-bomber-push-up': FLOOR,
  'donkey-kicks': FLOOR,
  'fire-hydrant': { yaw: 45, pitch: 14 },   // the leg comes out to the side: half from the front shows both that and the bent knee
  'side-crunch': { yaw: 20, pitch: 13 },    // lying across the view, as the side plank
  'back-extension': FLOOR,
  burpee: FLOOR,
  'burpee-no-jump': FLOOR,
  'skater-jumps': { yaw: 20, pitch: 10 },   // the bound goes from side to side: it shows from the front
  'pike-push-up': FLOOR,
  'russian-twists': { yaw: 30, pitch: 13 },
  'childs-pose': FLOOR,
  'cat-cow': FLOOR,
  cobra: FLOOR,
  'seated-forward-fold': FLOOR,
  'hip-flexor-stretch': { yaw: 58, pitch: 10 },
  'downward-dog': FLOOR,
  'reverse-crunch': FLOOR,
  'flutter-kicks': FLOOR,
  'side-lying-leg-raise': { yaw: 20, pitch: 13 },   // lying across the view, as the side crunch: the leg goes up in its plane
  'single-leg-glute-bridge': FLOOR,
  'split-squat': { yaw: 58, pitch: 10 },
  'sumo-squat': { yaw: 20, pitch: 10 },             // how wide the feet stand shows from the front
  'straight-leg-kickback': FLOOR,
  'standing-knee-to-elbow': { yaw: 20, pitch: 10 }, // the elbow crosses over to the knee: that shows from the front
  'sit-up': FLOOR,
  'side-plank-hip-raise': { yaw: 20, pitch: 13 },   // lying across the view, as the side plank
  'plank-leg-raise': FLOOR,
  'leg-wipers': { yaw: 35, pitch: 18 },             // more from the head and from above: the legs go to both sides
  'v-up': FLOOR,
  'ski-jumps': { yaw: 20, pitch: 10 },              // from the front: the jump goes from side to side
  'cross-country-skier': { yaw: 58, pitch: 10 },    // from the side: the feet change places front to back
  'tuck-jumps': { yaw: 40, pitch: 10 },
  'shoulder-circles': { yaw: 35, pitch: 10 },       // a little more from the side: the shoulders go back and forward as well as up
  'side-bends': { yaw: 10, pitch: 10 },             // from the front: the trunk leans from side to side
  'forward-back-bends': { yaw: 60, pitch: 10 },     // from the side: the trunk folds forward and leans back
  windmill: { yaw: 20, pitch: 10 },                 // from the front: how wide the feet stand, and the arms in one line
  'big-arm-circles': { yaw: 50, pitch: 10 },        // half from the side: the circles go past the head front to back
  woodchopper: { yaw: 55, pitch: 10 },              // from the side: the fold, and the arms on their way between the legs
  'close-grip-push-up': { yaw: 40, pitch: 13 },     // half from the front: how close the hands stand, and the elbows going back
  'roll-up': FLOOR,
  'butterfly-stretch': { yaw: 20, pitch: 13 },      // from the front: the knees out to both sides
  'push-up-leg-raise': FLOOR,
  'rower-sit-up': FLOOR,
  'plank-arm-leg-raise': FLOOR,
  'side-leg-swings': { yaw: 12, pitch: 10 },        // from the front: the leg swings from side to side
  'lying-hamstring-stretch': FLOOR,
  'high-jumper': { yaw: 50, pitch: 10 },            // more from the side: the arms swing forward and back
  'squat-toe-touch': { yaw: 55, pitch: 10 },        // from the side: the trunk folds down to the toes
  'side-plank-leg-raise': { yaw: 20, pitch: 13 },   // lying across the view, as the side plank
  'standing-knee-hug': { yaw: 35, pitch: 10 },
  'side-lying-quad-stretch': { yaw: 25, pitch: 30 }, // from above: the foot is held behind the body
  'lying-twist': { yaw: 55, pitch: 18 },            // a little from above: the knee goes across the body
  'pull-up': { yaw: 25, pitch: 6 },                 // nearly from the front: the bar across the view, the chin over it
  'dead-hang': { yaw: 25, pitch: 6 },
  'hanging-knee-raise': { yaw: 50, pitch: 6 },      // more from the side: the knees come up in front
  'bar-dip': { yaw: 40, pitch: 8 },                 // half from the side: both bars, and the elbows going back
  'inverted-row': { yaw: 62, pitch: 10 },           // from the side: the line of the body under the bars
  'goblet-squat': { yaw: 30, pitch: 10 },           // as the squat
  'dumbbell-row': { yaw: 62, pitch: 10 },           // from the side: the trunk folded forward, the elbows going back
  'dumbbell-floor-press': { yaw: 58, pitch: 13 },   // as the other exercises on the back
  'dumbbell-shoulder-press': { yaw: 15, pitch: 8 }, // nearly from the front: both arms and the line of the two weights
  'dumbbell-deadlift': { yaw: 65, pitch: 10 },      // from the side: the hips going back, the flat back
  'dumbbell-curl': { yaw: 40, pitch: 8 },           // half from the side: the elbows at the ribs and the forearms coming up
  'dumbbell-triceps-extension': { yaw: 58, pitch: 13 }, // as the other exercises on the back
  'dumbbell-lunge': { yaw: 58, pitch: 10 },         // as the reverse lunge
  'dumbbell-russian-twist': { yaw: 30, pitch: 13 }, // as the Russian twist
  // With a barbell nothing is seen from the side: the near plate stands in front of the body.
  'barbell-squat': { yaw: 30, pitch: 10 },          // as the squat
  'barbell-row': { yaw: 48, pitch: 12 },            // half from the side: the folded trunk, the bar coming up to it
  'barbell-floor-press': { yaw: 48, pitch: 18 },    // over the near plate
  'barbell-overhead-press': { yaw: 15, pitch: 8 },  // nearly from the front: the whole bar over the head
  'barbell-deadlift': { yaw: 48, pitch: 12 },       // half from the side: the hips going back, the bar by the legs
  'barbell-curl': { yaw: 40, pitch: 8 },            // as with the dumbbells
  'barbell-triceps-extension': { yaw: 48, pitch: 18 }, // over the near plate
  'barbell-lunge': { yaw: 42, pitch: 10 },          // the bar across the back, the knee by the floor
  'barbell-glute-bridge': { yaw: 48, pitch: 18 },   // over the near plate
};

// The moment of each clip that tells the exercise apart in a still picture: the bottom of a
// squat, the top of a bridge, the arms up in a jumping jack. As a share of the clip. Temporary
// home, like the cameras above.
const POSTERS = {
  squat: 0.44,
  'jump-squat': 0.46,   // the push off the floor: in the air it is a person standing
  'jumping-jacks': 0.5,
  'high-knees': 0.25,
  'forward-lunges': 0.25,
  'glute-bridge': 0.46,
  crunches: 0.45,
  'floor-dips': 0.43,
  'push-up': 0.44,
  'knee-push-up': 0.44,
  'push-up-rotation': 0.35,
  'mountain-climbers': 0,
  plank: 0,
  'side-plank': 0,
  'bird-dog': 0.26,     // the arm and the opposite leg out, held
  'leg-raises': 0.2,    // the legs half way up: upright, they are a pair of posts
  'march-arm-swings': 0.25,   // a knee up and the opposite arm forward
  'arm-circles': 0.063,       // a quarter of the first round: the arms level, a little forward
  'torso-twists': 0.125,      // turned to one side as far as it goes: the count of one
  'hip-circles': 0.082,       // the pelvis out to one side
  'butt-kicks': 0.25,
  'calf-raises': 0.42,
  'reverse-lunges': 0.25,
  'side-lunges': 0.25,
  superman: 0.45,             // up: arms, chest and legs off the floor
  'plank-shoulder-taps': 0.74, // a hand on the opposite shoulder
  'dead-bug': 0.24,           // an arm and the opposite leg stretched out
  'bicycle-crunches': 0.5,    // a knee in and the opposite elbow towards it
  'burpee-no-push-up': 0.26,  // the feet in the air on their way back: the crouch and the plank are other exercises
  'split-squat-jumps': 0,     // the bottom of the lunge it jumps from: in the air it is a person in mid-stride
  'wide-push-up': 0.2,        // half way down: the hands wide and the elbows going out; at the bottom it is small and flat
  'dive-bomber-push-up': 0.19, // the dive: the hips still high, the chest down between the hands; its ends are other exercises
  'donkey-kicks': 0.48,       // the leg straight out behind at the height of the hip
  'fire-hydrant': 0.47,       // the bent leg out to the side
  'side-crunch': 0.44,        // up: the upper body and both feet off the floor
  'back-extension': 0.44,     // up: the upper body and the legs off the floor, the hands behind the head
  burpee: 0.37,               // the bottom of its push-up: what the burpee without the push-up, the tile beside it, does not have
  'burpee-no-jump': 0.25,     // one foot behind, the other still under the hips: the step that makes it the quiet one
  'skater-jumps': 0.25,       // down on one leg, the other crossed behind
  'pike-push-up': 0.44,       // the head down by the hands, the hips high: its top is the downward dog
  'russian-twists': 0.25,     // turned to one side, the hands by the hip
  'childs-pose': 0,
  'cat-cow': 0.25,            // the cat: the back rounded up; the cow is nearer to plain hands and knees
  cobra: 0.5,                 // up: the chest off the floor, the pelvis on it
  'seated-forward-fold': 0.5, // folded over the legs
  'hip-flexor-stretch': 0.5,  // the hips forward, the kneeling thigh sloping back
  'downward-dog': 0.5,        // the heels down
  'reverse-crunch': 0.45,     // the knees drawn in, the seat off the floor
  'flutter-kicks': 0.25,      // one leg up, the other low
  'side-lying-leg-raise': 0.45, // the upper leg up
  'single-leg-glute-bridge': 0.46, // up: the hips high on one leg, the other leg along its thigh
  'split-squat': 0.46,        // the bottom: the back knee by the floor
  'sumo-squat': 0.44,         // the bottom: the knees out over the toes
  'straight-leg-kickback': 0.46, // the straight leg up behind
  'march-high-knees': 0.25,   // a knee up, the thigh level
  'standing-knee-to-elbow': 0.25, // the elbow at the opposite knee
  'sit-up': 0.48,             // up: sitting, the hands behind the head
  'side-plank-hip-raise': 0.45, // the hips down by the floor: at the top it is the side plank
  'plank-leg-raise': 0.24,    // a straight leg up behind
  'jog-in-place': 0.25,       // one foot up behind
  hops: 0.75,                 // the top of a hop: on the floor it is a person standing
  'leg-wipers': 0.25,         // both legs down at one side
  'v-up': 0.45,               // folded: the trunk and the legs up
  'ski-jumps': 0.33,          // in the air, on the way to one side: on the floor it is a person standing
  'cross-country-skier': 0,   // landed: one foot in front, the arm of the other side forward
  'tuck-jumps': 0.52,         // the knees up at the top of the jump
  'shoulder-circles': 0,      // the shoulders up by the ears
  'side-bends': 0.125,        // leaning over to one side: the count of one
  'forward-back-bends': 0.162, // folded forward, the back long: the count of one
  'half-squat': 0.44,         // the bottom: the knees half bent, the arms forward
  windmill: 0.235,            // one hand at the opposite shin, the other arm up
  'overhead-reach-breath': 0.45, // the arms overhead
  'tiptoe-squat': 0.53,       // the bottom: on the toes, the seat by the heels, the knees out
  'big-arm-circles': 0.09,    // the arms on their way up in front: overhead it is the overhead reach
  woodchopper: 0.3,           // the trunk folding, the arms coming down between the knees
  'close-grip-push-up': 0.2,  // half way down: the hands close and the elbows going back; at the bottom it is small and flat
  'roll-up': 0.2,             // half way up, the arms reaching over: folded it is the seated forward fold
  'butterfly-stretch': 0.5,   // the knees down by the floor
  // going up onto the toes, the arms on their way overhead: at the bottom it is the squat, and
  // at the top the fingertips leave the picture of a card
  'squat-calf-raise': 0.64,
  'push-up-leg-raise': 0.22,  // the bottom of the first push-up, a leg up behind
  'rower-sit-up': 0.48,       // sitting, the knees at the chest and the arms reaching past them
  'plank-arm-leg-raise': 0.25, // an arm reaching forward and the opposite leg up
  'side-leg-swings': 0.5,     // the leg out to the side
  'lying-hamstring-stretch': 0.5, // the leg upright in both hands
  // on the way up in the high jump, the arms up and forward: at the very top, with the arms
  // straight overhead, the fingertips leave the picture of a card
  'high-jumper': 0.53,
  'squat-toe-touch': 0.75,    // folded forward, the fingers at the floor: the squat is another exercise's picture
  'side-plank-leg-raise': 0.43, // the upper leg up
  'standing-knee-hug': 0.25,  // the first knee in both hands
  'side-lying-quad-stretch': 0.5, // the foot in the hand, the heel at the seat
  'lying-twist': 0.5,         // the knee across the body, low over the floor
  'pull-up': 0.46,            // the top: the chin over the bar
  'hanging-knee-raise': 0.45, // the knees up, the thighs level
  'bar-dip': 0.45,            // the bottom: the elbows bent, the shoulders down by them
  'inverted-row': 0.44,       // the top: the chest at the bars
  'goblet-squat': 0.44,               // the bottom of the squat, the dumbbell under the chin
  'dumbbell-row': 0.44,               // the top: the hands by the waist
  'dumbbell-floor-press': 0.14,       // near the bottom: the elbows out by the floor, the forearms upright
  'dumbbell-shoulder-press': 0.14,    // near the bottom: the weights beside the ears
  'dumbbell-deadlift': 0.46,          // the bottom: the trunk folded, the weights below the knees
  'dumbbell-curl': 0.3,               // on the way up: the forearms level
  'dumbbell-triceps-extension': 0.44, // the bottom: the elbows up, the weights beside the head
  'dumbbell-lunge': 0.25,             // the bottom of the first lunge
  'dumbbell-russian-twist': 0.25,     // turned to one side, the dumbbell by the hip
  'barbell-squat': 0.44,              // the bottom of the squat, the bar on the back
  'barbell-row': 0.44,                // the top: the bar at the lower ribs
  'barbell-floor-press': 0.14,        // near the bottom: the elbows out by the floor, the bar over the chest
  'barbell-overhead-press': 0.3,      // on the way up: the bar over the forehead, the elbows still bent
  'barbell-deadlift': 0.46,           // the bottom: the trunk folded, the bar below the knees
  'barbell-curl': 0.3,                // on the way up: the forearms level
  'barbell-triceps-extension': 0.44,  // the bottom: the elbows up, the bar over the top of the head
  'barbell-lunge': 0.25,              // the bottom of the first lunge
  'barbell-glute-bridge': 0.46,       // up: the hips high under the bar
};

// A movement the model does not have yet. The figure then stands still, on the first frame of
// this clip, which is a person standing upright: going on with the exercise before would show
// the wrong movement with full confidence.
const STANDING = 'squat';

// What some exercises are done on: a pull-up bar, a pair of dip bars. It is not part of the
// figure. The model carries it beside the clip as a few rods (tools/figure/build_figures.py,
// APPARATUS), and the page draws them while that clip is the one on screen. What an exercise
// is done with, in the hands - a dumbbell - comes the same way (HELD), each rod with the name
// of the bone that takes it along. Nobody chooses its colour: steel, in the tone that reads on
// the background.
const STEEL = { onLight: '#7A8288', onDark: '#A4ACB2' };
const ROD_SIDES = 14;
const PLATE_SIDES = 28;   // a rod as thick as a plate shows its corners with fewer
const THICK_ROD = 0.1;    // metres of radius from which a rod is drawn with the sides of a plate
// What is held in the hands and still reaches far from them: the bar of a barbell and its
// plates. A dumbbell is within a hand of the joints a movement is measured by; these are not,
// so the space of the movement is measured with them (measure()).
const LONG_ROD = 0.6;     // metres from end to end
const SWEEP_MARGIN = 0.14; // limbs have thickness; the head is wider than its bone
const UP = new Vector3(0, 1, 0);
// The joints of the fingers, by the names the model gives them (tools/figure/human.py).
const FINGER_JOINT = /^(fingers|fingertips|thumb)_/;

const FOV = 30;
const FADE_SECONDS = 0.35;
const MAX_PIXEL_RATIO = 2;

const canvas = document.getElementById('stage');
const readout = document.getElementById('readout');

const asked = (name) => (/^[0-9a-f]{6}$/i.test(query.get(name) ?? '') ? `#${query.get(name)}` : '');

const state = {
  background: BACKGROUNDS[query.get('theme')] ?? BACKGROUNDS.light,
  colors: { skin: asked('skin'), hair: asked('hair'), shirt: asked('shirt'), shorts: asked('shorts'), accent: asked('accent') },
  // Inside the app the host names the figure, and nothing is loaded before it has: a guess
  // would be fetched and built only to be thrown away.
  figure: window.HybridWebView ? null : (query.get('figure') ?? 'a'),
  exercise: query.get('exercise') ?? 'squat',
  // The second side of an exercise done one side at a time. Its clip shows the first side only;
  // the other one is the same movement with left and right swapped.
  mirrored: query.get('mirror') === '1',
  playing: true,
  reduceMotion: false,
  freeze: query.has('freeze') ? Number(query.get('freeze')) : null,
};

let renderer, scene, camera, keyLight, ground;
let model = null;        // { root, mixer, actions, bounds, bones (those that measure), props, held }
let own = {};            // the colours the loaded model came with, by surface
let current = null;      // the action that is playing
let dirty = true;        // something changed that needs a new frame even when paused
// Inside the app the host decides the colours, so nothing is shown until it has said them.
const hosted = Boolean(window.HybridWebView);
let themed = !hosted;    // the colours are the ones to show: the host's, or the figure's own when alone
let shown = false;       // the first frame in those colours has been drawn
let loading = 0;         // the newest figure request; an older one that finishes late is dropped
let wanted = null;       // list pictures asked for before there was a figure to draw them from

// Everything is drawn from both sides. A sleeve stands off the arm, and an arm that reaches for
// the camera shows the inside of it; the skin the clothes hide is not in the model, so a look
// into a sleeve also meets the skin of the neck from behind. Drawn from one side only, either
// would be a hole to the background.
const materials = Object.fromEntries(Object.entries(SURFACES).map(([name, surface]) => [name, new MeshStandardMaterial({
  roughness: surface.roughness, metalness: 0, side: DoubleSide,
})]));
const steel = new MeshStandardMaterial({ roughness: 0.5, metalness: 0.15 });

// The camera eases towards `goal`; dragging adds an offset on top of the exercise's own angle.
const view = {
  yaw: 0, pitch: 0, distance: 6, target: new Vector3(0, 0.9, 0),
  goal: { yaw: 0, pitch: 0, distance: 6, target: new Vector3(0, 0.9, 0) },
  offsetYaw: 0, offsetPitch: 0,
  snap: true,
};

const frames = { times: [], last: 0, drawn: 0, first: 0 };

function post(message) {
  try {
    window.HybridWebView?.SendRawMessage(message);
  } catch {
    // no host: running in a plain browser
  }
}

function start() {
  try {
    renderer = new WebGLRenderer({ canvas, antialias: true, alpha: false, powerPreference: 'high-performance' });
  } catch (error) {
    post(`failed:webgl ${error?.message ?? ''}`.trim());
    return;
  }
  renderer.setPixelRatio(Math.min(window.devicePixelRatio || 1, MAX_PIXEL_RATIO));
  renderer.shadowMap.enabled = true;
  renderer.shadowMap.type = PCFSoftShadowMap;

  scene = new Scene();
  camera = new PerspectiveCamera(FOV, 1, 0.1, 50);

  const sky = new HemisphereLight(0xffffff, 0x8a8a8a, 2.1);
  scene.add(sky);
  keyLight = new DirectionalLight(0xffffff, 1.9);
  keyLight.position.set(2.2, 4.5, 3.2);
  keyLight.castShadow = true;
  keyLight.shadow.mapSize.set(1024, 1024);
  keyLight.shadow.bias = -0.0004;
  keyLight.shadow.normalBias = 0.02;
  scene.add(keyLight, keyLight.target);

  ground = new Mesh(new PlaneGeometry(12, 12), new ShadowMaterial({ opacity: 0.2 }));
  ground.rotation.x = -Math.PI / 2;
  ground.receiveShadow = true;
  scene.add(ground);

  applyColors();
  resize();
  window.addEventListener('resize', resize);
  document.addEventListener('visibilitychange', () => { frames.last = 0; dirty = true; });
  bindPointer();
  if (hosted) document.documentElement.classList.add('hosted');
  if (query.has('shoot')) {
    wanted = {
      names: query.get('shoot').split(',').filter(Boolean),
      pixels: Number(query.get('pixels')) || 168,
      background: asked('tile'),
      board: true,
    };
  }
  post('ready');
  if (state.figure) loadFigure(state.figure);
  requestAnimationFrame(tick);
}

async function loadFigure(id) {
  const request = ++loading;
  try {
    const gltf = await new GLTFLoader().loadAsync(`figure-${id}.glb`);
    if (request !== loading) return;
    if (model) discard(model);

    const root = gltf.scene;
    const bones = [];
    let skin = null;
    own = {};
    root.traverse((node) => {
      if (node.isBone) bones.push(node);
      if (node.isSkinnedMesh) skin ??= node;
      if (node.isMesh) {
        const name = node.material.name in materials ? node.material.name : 'skin';
        own[name] = node.material.color.clone();
        node.material = materials[name];
        node.castShadow = true;
        // the bind-pose bounds say nothing about where a plank puts the body
        node.frustumCulled = false;
      }
    });
    scene.add(root);

    // The space the figure takes is measured by its joints without those of the fingers: a hand
    // is measured by its wrist, as it was before the fingers had joints of their own, so every
    // movement is framed as it was. The watch app measures the same way (FigureModel.swept).
    const measured = bones.filter((bone) => !FINGER_JOINT.test(bone.name));

    const mixer = new AnimationMixer(root);
    const actions = {};
    const bounds = {};
    const props = {};
    const held = {};
    for (const clip of gltf.animations) {
      const action = mixer.clipAction(clip);
      action.setLoop(LoopRepeat, Infinity);
      actions[clip.name] = action;
      const carried = clip.userData?.held;
      if (skin && Array.isArray(carried) && carried.length) held[clip.name] = carry(carried, skin);
      bounds[clip.name] = measure(root, measured, mixer, action, clip.duration, held[clip.name]);
      const rods = clip.userData?.rods;
      if (Array.isArray(rods) && rods.length) props[clip.name] = raise(rods, bounds[clip.name]);
    }
    // after the measuring, and after the figure's surfaces got their materials: these keep their own
    for (const group of Object.values(props)) root.add(group);
    for (const groups of Object.values(held)) for (const { bone, group } of groups) bone.add(group);
    mixer.stopAllAction();
    model = { root, mixer, actions, bounds, bones: measured, props, held };
    root.scale.x = state.mirrored ? -1 : 1;
    applyColors();
    current = null;
    view.snap = true;
    showExercise(state.exercise, true);
    reveal();
    takePictures();
  } catch (error) {
    if (request === loading) post(`failed:model ${error?.message ?? ''}`.trim());
  }
}

// The figure that was on screen before another one took its place. The materials are shared and
// stay; the mesh buffers and the bone texture are this figure's own and would otherwise stay on
// the graphics card for as long as the page lives.
function discard(old) {
  old.mixer.stopAllAction();
  old.mixer.uncacheRoot(old.root);
  scene.remove(old.root);
  old.root.traverse((node) => {
    if (!node.isMesh) return;
    node.geometry.dispose();
    node.skeleton?.dispose();
  });
}

// Draws the first frame anyone sees and says so. It does not wait for tick(): a web view the host
// still keeps invisible is not promised animation frames, and the host shows it on this message.
function reveal() {
  if (shown || !model || !themed) return;
  shown = true;
  easeCamera(0);
  model.mixer.update(0);
  renderer.render(scene, camera);
  frames.first = Math.round(performance.now());   // since the page began to load
  canvas.classList.add('shown');
  post('shown');
}

// The space a clip sweeps through, from the joints, so the camera can frame the whole movement
// instead of chasing the figure. What the hands carry far out of their reach - a barbell - is
// in it too, wherever the movement takes it.
function measure(root, bones, mixer, action, duration, carried = []) {
  const box = new Box3();
  const point = new Vector3();
  const place = new Matrix4();
  action.reset().play();
  const samples = 12;
  for (let i = 0; i < samples; i++) {
    mixer.setTime((duration * i) / samples);
    root.updateMatrixWorld(true);
    for (const bone of bones) box.expandByPoint(bone.getWorldPosition(point));
    for (const { bone, group, far } of carried) {
      if (!far.length) continue;
      place.multiplyMatrices(bone.matrixWorld, group.matrix);
      for (const { start, end, radius } of far) reach(box, start, end, radius, place);
    }
  }
  action.stop();
  mixer.setTime(0);
  box.expandByScalar(SWEEP_MARGIN);
  box.min.y = 0;
  return box;
}

// Makes a box hold a rod that stands where `place` puts it: both ends, and around each as much
// of its thickness as the margin of the space does not cover already.
function reach(box, start, end, radius, place) {
  const a = start.clone().applyMatrix4(place);
  const b = end.clone().applyMatrix4(place);
  const along = b.clone().sub(a).normalize();
  const out = Math.max(0, radius - SWEEP_MARGIN);
  // a disc across the rod reaches this far along each axis of the world
  const wide = new Vector3(
    out * Math.sqrt(Math.max(0, 1 - along.x * along.x)),
    out * Math.sqrt(Math.max(0, 1 - along.y * along.y)),
    out * Math.sqrt(Math.max(0, 1 - along.z * along.z)),
  );
  for (const tip of [a, b]) {
    box.expandByPoint(point3(tip, wide, 1)).expandByPoint(point3(tip, wide, -1));
  }
}

function point3(from, by, sign) {
  return new Vector3(from.x + sign * by.x, from.y + sign * by.y, from.z + sign * by.z);
}

// The rods of one clip as a group that goes with the figure, hidden until that clip is on
// screen. The space the clip takes grows to hold them, so the camera frames the bar as well.
function raise(rods, box) {
  const group = new Group();
  group.visible = false;
  for (const [ax, ay, az, bx, by, bz, radius] of rods) {
    const start = new Vector3(ax, ay, az);
    const end = new Vector3(bx, by, bz);
    group.add(rod(start, end, radius));
    box.expandByPoint(start).expandByPoint(end);
  }
  return group;
}

// One rod, from one point to another.
function rod(start, end, radius) {
  const sides = radius >= THICK_ROD ? PLATE_SIDES : ROD_SIDES;
  const made = new Mesh(new CylinderGeometry(radius, radius, start.distanceTo(end), sides), steel);
  made.position.copy(start).add(end).multiplyScalar(0.5);
  made.quaternion.setFromUnitVectors(UP, end.clone().sub(start).normalize());
  made.castShadow = true;
  return made;
}

// What one clip is done with, in the hands: its rods, each in the group of the bone that takes
// it along, hidden until that clip is on screen. The ends of a rod are points of the rest pose,
// and a bone moves them the way it moves the skin: from where the rest pose has them. So each
// group begins by undoing where its bone stands at rest, which is what the model's skin keeps
// for every bone. The space of the clip needs no room for a dumbbell: it is within a hand of the
// joints that the space is measured by. A rod that is long or thick is kept apart (`far`), for
// measure() to make room for.
function carry(held, skin) {
  const groups = [];
  const { bones, boneInverses } = skin.skeleton;
  for (const [name, ax, ay, az, bx, by, bz, radius] of held) {
    const index = bones.findIndex((bone) => bone.name === name);
    if (index < 0) continue;
    let mine = groups.find((made) => made.bone === bones[index]);
    if (!mine) {
      mine = { bone: bones[index], group: new Group(), far: [] };
      mine.group.visible = false;
      mine.group.matrixAutoUpdate = false;
      mine.group.matrix.multiplyMatrices(boneInverses[index], skin.bindMatrix);
      groups.push(mine);
    }
    const start = new Vector3(ax, ay, az);
    const end = new Vector3(bx, by, bz);
    mine.group.add(rod(start, end, radius));
    if (start.distanceTo(end) > LONG_ROD || radius > SWEEP_MARGIN) mine.far.push({ start, end, radius });
  }
  return groups;
}

// Puts on the stage what this clip is done on or with and takes away what any other was. A
// cut: the figure fades from one movement into the next, a bar or a dumbbell does not.
function stage(name) {
  for (const [clip, group] of Object.entries(model.props)) group.visible = clip === name;
  for (const [clip, groups] of Object.entries(model.held)) {
    for (const { group } of groups) group.visible = clip === name;
  }
}

// The clip that shows the exercise asked for: its own, or the standing one when it has none.
function clipName() {
  return model.actions[state.exercise] ? state.exercise : STANDING;
}

function showExercise(name, instant = false) {
  state.exercise = name;
  if (!model) return;
  const known = Boolean(model.actions[name]);
  const next = model.actions[clipName()];
  if (!next) return;
  stage(clipName());
  // before anything is on screen there is nothing to fade from
  instant = instant || !shown || state.reduceMotion;
  const fade = instant ? 0 : FADE_SECONDS;
  if (next !== current) {
    next.reset().setEffectiveWeight(1).play();
    if (current && fade > 0) current.crossFadeTo(next, fade, false);
    else if (current) current.stop();
    current = next;
  } else {
    next.time = 0;
  }
  next.paused = !known;
  if (state.freeze !== null) next.time = next.getClip().duration * state.freeze;

  aim();
  view.offsetYaw = 0;
  view.offsetPitch = 0;
  if (instant) view.snap = true;
  frameExercise();
  dirty = true;
}

// Where the camera stands for the exercise on screen. A mirrored figure is watched from the
// mirrored place, so the second side is the picture of the first one, mirrored.
function aim() {
  const angles = VIEWS[state.exercise] ?? VIEWS.default;
  const yaw = query.has('yaw') ? Number(query.get('yaw')) : angles.yaw;
  view.goal.yaw = state.mirrored ? -yaw : yaw;
  view.goal.pitch = query.has('pitch') ? Number(query.get('pitch')) : angles.pitch;
}

// Turns the figure to its other side, or back. A cut, not a fade and not a swing of the camera:
// either would show a body blending with its own mirror image.
function mirror(on) {
  if (on === state.mirrored) return;
  state.mirrored = on;
  if (!model) return;
  model.root.scale.x = on ? -1 : 1;
  for (const action of Object.values(model.actions)) if (action !== current) action.stop();
  current?.stopFading().setEffectiveWeight(1);
  aim();
  view.offsetYaw = -view.offsetYaw;
  view.snap = true;
  frameExercise();
  dirty = true;
}

// Finds the closest distance from which the whole box is inside the picture at the goal angle.
function frameExercise() {
  if (!model) return;
  const swept = model.bounds[clipName()];
  if (!swept) return;
  // the clip was measured on its first side
  const box = state.mirrored
    ? new Box3(new Vector3(-swept.max.x, swept.min.y, swept.min.z), new Vector3(-swept.min.x, swept.max.y, swept.max.z))
    : swept;
  const yaw = MathUtils.degToRad(view.goal.yaw + view.offsetYaw);
  const pitch = MathUtils.degToRad(view.goal.pitch + view.offsetPitch);
  const placed = fit(box, yaw, pitch);
  view.goal.distance = placed.distance;
  view.goal.target.copy(placed.target);
  light(box, placed.target);
}

// Where to look and from how far, so the whole box is inside the picture at these angles, with
// some air around it. Leaves the camera at a far point on that line; whoever asks puts it where
// it belongs.
function fit(box, yaw, pitch, air = 1.06) {
  const target = box.getCenter(new Vector3());
  const probe = 10;
  camera.position.copy(orbit(target, yaw, pitch, probe));
  camera.lookAt(target);
  camera.updateMatrixWorld(true);

  const tanV = Math.tan(MathUtils.degToRad(FOV) / 2);
  const tanH = tanV * camera.aspect;
  const corner = new Vector3();
  let extra = -Infinity;
  for (let i = 0; i < 8; i++) {
    corner.set(i & 1 ? box.max.x : box.min.x, i & 2 ? box.max.y : box.min.y, i & 4 ? box.max.z : box.min.z);
    corner.applyMatrix4(camera.matrixWorldInverse);
    extra = Math.max(extra, Math.abs(corner.x) / tanH + corner.z, Math.abs(corner.y) / tanV + corner.z);
  }
  return { target, distance: (probe + extra) * air };
}

// The shadow has to cover the same box, whatever the exercise.
function light(box, target) {
  const reach = box.getSize(new Vector3()).length() / 2 + 0.3;
  const shadow = keyLight.shadow.camera;
  shadow.left = shadow.bottom = -reach;
  shadow.right = shadow.top = reach;
  shadow.near = 0.5;
  shadow.far = 14;
  shadow.updateProjectionMatrix();
  keyLight.target.position.copy(target);
  keyLight.position.copy(target).add(new Vector3(2.2, 4.5, 3.2));
}

function orbit(target, yaw, pitch, distance) {
  return new Vector3(
    target.x + distance * Math.sin(yaw) * Math.cos(pitch),
    target.y + distance * Math.sin(pitch),
    target.z + distance * Math.cos(yaw) * Math.cos(pitch),
  );
}

// The space the figure takes as it stands right now, from the joints: what measure() takes for a
// whole clip, for one moment of it. A little tighter: a list picture is small, and the figure
// has to be as large in it as it can.
function poseBox() {
  const box = new Box3();
  const point = new Vector3();
  model.root.updateMatrixWorld(true);
  for (const bone of model.bones) box.expandByPoint(bone.getWorldPosition(point));
  box.expandByScalar(0.12);
  box.min.y = 0;
  return box;
}

// A film is a clip gone through once, in a row of frames. This many frames for a second of the
// clip, and no fewer and no more than these for a whole one. At eight a second the movement on
// the watch stepped like a slide show (the owner's word, 2026-12-11). Thirty is as often as the
// watch draws: a quick movement, which is a short clip, has a frame for every drawing. The most
// is what the format of a film allows (WatchFilm.MostFrames): a clip longer than two seconds is
// a slower movement, its frames stand further apart, and the watch shows each of them through
// the one before it. A pack of all the films is about thirteen megabytes, and it has to get to
// a watch over Bluetooth.
const FILM_RATE = 30;
const FILM_LEAST = 12;
const FILM_MOST = 64;
const FILM_QUALITY = 0.8;

// Pictures of exercises for a list: each clip stopped at its telling moment and drawn small, with
// the figure and the colours on screen, on the colour the host names. Each goes to the host as
// "picture:<exercise>:<base64 PNG>", and "pictures" follows the last. A movement the model does
// not have gets no picture: a person standing still under its name would be a wrong answer given
// with confidence. All of it happens between two frames; what was on screen is put back, from
// the beginning of its movement. Asked before there is a figure, it waits for one.
//
// Asked for films (the watch shows the exercise being done, spec 22, D12), each clip is gone
// through once instead: its frames stand side by side in one picture, drawn from one place for
// the whole clip, so that the figure moves and the picture around it does not. It goes to the
// host as "film:<exercise>:<frames>:<milliseconds>:<poster>:<base64 JPEG>": how many frames, how
// long the clip takes, and which frame is the telling moment of the still picture.
function takePictures() {
  if (!wanted || !model || !themed) return;
  const { names, pixels, background, board, film } = wanted;
  wanted = null;

  const size = renderer.getSize(new Vector2());
  const ratio = renderer.getPixelRatio();
  const aspect = camera.aspect;
  const kept = state.background;

  renderer.setPixelRatio(1);
  renderer.setSize(pixels, pixels, false);
  camera.aspect = 1;
  camera.updateProjectionMatrix();
  state.background = background || kept;
  applyColors();
  model.root.scale.x = 1;
  model.mixer.stopAllAction();
  const paste = board && !film ? contactSheet(names.length, pixels) : null;
  const strip = film ? document.createElement('canvas') : null;

  for (const name of names) {
    const action = model.actions[name];
    if (!action) continue;
    stage(name);

    if (strip) {
      const swept = model.bounds[name];
      if (!swept) continue;
      const seconds = action.getClip().duration;
      const count = MathUtils.clamp(Math.round(seconds * FILM_RATE), FILM_LEAST, FILM_MOST);
      const angles = VIEWS[name] ?? VIEWS.default;
      const yaw = MathUtils.degToRad(angles.yaw);
      const pitch = MathUtils.degToRad(angles.pitch);
      const placed = fit(swept, yaw, pitch, 1.02);
      camera.position.copy(orbit(placed.target, yaw, pitch, placed.distance));
      camera.lookAt(placed.target);
      light(swept, placed.target);

      // setting the size clears the strip of the film before
      strip.width = count * pixels;
      strip.height = pixels;
      const pen = strip.getContext('2d');
      action.reset().setEffectiveWeight(1).play();
      for (let i = 0; i < count; i++) {
        // the clip goes round: its end is its beginning, so the last frame stops one step short
        action.time = (seconds * i) / count;
        model.mixer.update(0);
        renderer.render(scene, camera);
        // copied at once: the drawing is not kept past this turn of the page
        pen.drawImage(canvas, i * pixels, 0, pixels, pixels);
      }
      action.stop();

      const poster = Math.min(count - 1, Math.round((POSTERS[name] ?? 0.5) * count));
      const picture = strip.toDataURL('image/jpeg', FILM_QUALITY).split(',')[1] ?? '';
      post(`film:${name}:${count}:${Math.round(seconds * 1000)}:${poster}:${picture}`);
      continue;
    }

    action.reset().setEffectiveWeight(1).play();
    action.time = action.getClip().duration * (POSTERS[name] ?? 0.5);
    model.mixer.update(0);

    const box = poseBox();
    const angles = VIEWS[name] ?? VIEWS.default;
    const yaw = MathUtils.degToRad(angles.yaw);
    const pitch = MathUtils.degToRad(angles.pitch);
    const placed = fit(box, yaw, pitch, 1);
    camera.position.copy(orbit(placed.target, yaw, pitch, placed.distance));
    camera.lookAt(placed.target);
    light(box, placed.target);
    renderer.render(scene, camera);

    // read at once: the drawing is not kept past this turn of the page
    if (paste) paste();
    else post(`picture:${name}:${canvas.toDataURL('image/png').split(',')[1] ?? ''}`);
    action.stop();
  }

  renderer.setPixelRatio(ratio);
  renderer.setSize(size.x, size.y, false);
  camera.aspect = aspect;
  camera.updateProjectionMatrix();
  state.background = kept;
  applyColors();
  model.root.scale.x = state.mirrored ? -1 : 1;
  current = null;
  showExercise(state.exercise, true);
  post('pictures');
}

// Standalone only: the pictures side by side over the page, to look at them in a browser.
function contactSheet(count, pixels) {
  const columns = Math.ceil(Math.sqrt(count));
  const sheet = document.createElement('canvas');
  sheet.width = columns * pixels;
  sheet.height = Math.ceil(count / columns) * pixels;
  sheet.style.position = 'fixed';
  sheet.style.left = '0';
  sheet.style.top = '0';
  document.body.append(sheet);
  const pen = sheet.getContext('2d');
  let drawn = 0;
  return () => {
    pen.drawImage(canvas, (drawn % columns) * pixels, Math.floor(drawn / columns) * pixels);
    drawn++;
  };
}

function applyColors() {
  for (const [name, material] of Object.entries(materials)) {
    const chosen = PAINTED.includes(name) ? state.colors[name] : '';
    if (chosen) material.color.set(chosen);
    else if (own[name]) material.color.copy(own[name]);
  }
  const background = new Color(state.background);
  renderer.setClearColor(background, 1);
  document.documentElement.style.backgroundColor = state.background;
  // a shadow that reads on cream is invisible on Midnight, and the other way round
  const luminance = 0.2126 * background.r + 0.7152 * background.g + 0.0722 * background.b;
  ground.material.opacity = luminance > 0.25 ? 0.16 : 0.45;
  steel.color.set(luminance > 0.25 ? STEEL.onLight : STEEL.onDark);
  dirty = true;
}

function resize() {
  const width = Math.max(1, canvas.clientWidth);
  const height = Math.max(1, canvas.clientHeight);
  renderer.setSize(width, height, false);
  camera.aspect = width / height;
  camera.updateProjectionMatrix();
  frameExercise();
  view.snap = true;
  dirty = true;
}

function bindPointer() {
  let drag = null;
  let lastTap = 0;
  canvas.addEventListener('pointerdown', (event) => {
    drag = { x: event.clientX, y: event.clientY, yaw: view.offsetYaw, pitch: view.offsetPitch, moved: false };
    canvas.setPointerCapture(event.pointerId);
  });
  canvas.addEventListener('pointermove', (event) => {
    if (!drag) return;
    const dx = event.clientX - drag.x;
    const dy = event.clientY - drag.y;
    if (Math.abs(dx) + Math.abs(dy) > 6) drag.moved = true;
    view.offsetYaw = drag.yaw - dx * 0.45;
    view.offsetPitch = MathUtils.clamp(drag.pitch + dy * 0.25, -view.goal.pitch + 2, 55 - view.goal.pitch);
    frameExercise();
    dirty = true;
  });
  const release = (event) => {
    if (!drag) return;
    if (!drag.moved) {
      const now = performance.now();
      if (now - lastTap < 320) resetView();
      lastTap = now;
    }
    drag = null;
    canvas.releasePointerCapture?.(event.pointerId);
  };
  canvas.addEventListener('pointerup', release);
  canvas.addEventListener('pointercancel', release);
}

function resetView() {
  view.offsetYaw = 0;
  view.offsetPitch = 0;
  if (state.reduceMotion) view.snap = true;
  frameExercise();
  dirty = true;
}

function tick(now) {
  requestAnimationFrame(tick);
  if (document.hidden) return;
  const delta = frames.last ? Math.min((now - frames.last) / 1000, 0.1) : 0;
  const moving = state.playing && state.freeze === null;

  if (frames.last && moving) {
    frames.times.push(now - frames.last);
    if (frames.times.length > 180) frames.times.shift();
  }
  frames.last = now;

  const cameraMoved = easeCamera(delta);
  if (!moving && !cameraMoved && !dirty) return;

  if (model) model.mixer.update(moving ? delta : 0);
  renderer.render(scene, camera);
  frames.drawn++;
  dirty = false;

  if (readout && frames.drawn % 20 === 0) {
    const s = stats();
    readout.textContent = `${s.fps} fps · worst ${s.worstMs} ms · ${s.triangles} tris · ${s.width}×${s.height} @${s.pixelRatio} · page ${s.firstFrameMs} ms`;
  }
}

function easeCamera(delta) {
  const goalYaw = view.goal.yaw + view.offsetYaw;
  const goalPitch = view.goal.pitch + view.offsetPitch;
  const before = view.yaw + view.pitch + view.distance + view.target.x + view.target.y + view.target.z;
  if (view.snap) {
    view.yaw = goalYaw;
    view.pitch = goalPitch;
    view.distance = view.goal.distance;
    view.target.copy(view.goal.target);
    view.snap = false;
  } else {
    const k = 1 - Math.exp(-delta * 9);
    view.yaw += (goalYaw - view.yaw) * k;
    view.pitch += (goalPitch - view.pitch) * k;
    view.distance += (view.goal.distance - view.distance) * k;
    view.target.lerp(view.goal.target, k);
  }
  camera.position.copy(orbit(view.target, MathUtils.degToRad(view.yaw), MathUtils.degToRad(view.pitch), view.distance));
  camera.lookAt(view.target);
  const after = view.yaw + view.pitch + view.distance + view.target.x + view.target.y + view.target.z;
  return Math.abs(after - before) > 1e-4;
}

function stats() {
  const times = frames.times;
  const mean = times.length ? times.reduce((a, b) => a + b, 0) / times.length : 0;
  const size = renderer.getSize(new Vector3());
  return {
    fps: mean ? Math.round(1000 / mean) : 0,
    worstMs: times.length ? Math.round(Math.max(...times)) : 0,
    samples: times.length,
    firstFrameMs: frames.first,
    triangles: renderer.info.render.triangles,
    width: Math.round(size.x * renderer.getPixelRatio()),
    height: Math.round(size.y * renderer.getPixelRatio()),
    pixelRatio: renderer.getPixelRatio(),
  };
}

// What the host may ask for. Arguments are strings, numbers and booleans.
const api = {
  setExercise(name) { showExercise(String(name)); },
  setMirrored(on) { mirror(Boolean(on)); },
  setFigure(id) {
    if (String(id) === state.figure) return;
    state.figure = String(id);
    if (renderer) loadFigure(state.figure);
  },
  // '#RRGGBB' each; an empty string for anything but the background keeps the figure's own colour
  setColors(background, skin, hair, shirt, shorts, accent) {
    state.background = String(background);
    state.colors = { skin, hair, shirt, shorts, accent };
    themed = true;
    if (renderer) { applyColors(); reveal(); takePictures(); }
  },
  // Pictures for a list of exercises: their names in one string with commas between, the side of
  // the square in pixels, the colour they stand on. They come back as messages: see takePictures().
  shoot(names, pixels, background) {
    wanted = {
      names: String(names).split(',').filter(Boolean),
      pixels: MathUtils.clamp(Math.round(Number(pixels)) || 168, 32, 512),
      background: String(background ?? ''),
    };
    if (renderer) takePictures();
  },
  // The same for films: each exercise gone through once, its frames side by side in one picture.
  // They come back as "film:…" messages: see takePictures().
  film(names, pixels, background) {
    wanted = {
      names: String(names).split(',').filter(Boolean),
      pixels: MathUtils.clamp(Math.round(Number(pixels)) || 200, 32, 512),
      background: String(background ?? ''),
      film: true,
    };
    if (renderer) takePictures();
  },
  setPlaying(playing) { state.playing = Boolean(playing); frames.last = 0; dirty = true; },
  setReduceMotion(on) { state.reduceMotion = Boolean(on); },
  setDebug(on) { if (readout) readout.hidden = !on; },
  resetView,
  stats() { return renderer ? JSON.stringify(stats()) : '{}'; },
};

// The same calls by hand, in a plain browser or a web inspector.
window.figure = api;

// The host's calls arrive as one raw message: a JSON list of [name, ...arguments], carried out in
// order. Not as script: a HybridWebView on iOS and Windows runs host script through eval(), which
// this page's content policy forbids, so on an iPhone such calls were dropped without a word.
window.addEventListener('HybridWebViewMessageReceived', (event) => {
  let calls;
  try {
    calls = JSON.parse(event.detail?.message);
  } catch {
    return;
  }
  if (!Array.isArray(calls)) return;
  for (const call of calls) {
    if (!Array.isArray(call)) continue;
    const [name, ...args] = call;
    if (Object.prototype.hasOwnProperty.call(api, name)) api[name](...args);
  }
});

if (query.has('debug') && readout) readout.hidden = false;
start();
