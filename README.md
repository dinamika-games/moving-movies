# moving-movies

![Moving Movies in use: on the left the laptop's feedback screen with the camera image, the skeleton and the movement ring on the chest, on the right the movie screen; sitting still empties the ring and the movie fades to dark, flapping the arms fills the ring again and the movie comes back (the feedback drawn brighter than usual, the face blurred)](docs/moving-movies.gif)

Move while watching a movie to undark your screen.

A webcam watches the sofa. Every repetition of an easy exercise banks a few seconds of full
brightness. If someone stops moving, *their part* of the movie screen fades to dark until
they exercise again.

![How Moving Movies works: three people on a sofa in front of a laptop camera; the movie screen is split into one slice per person, and the slice of the person who sits still is dimmed](docs/how_it_works.svg)

* **Laptop screen**: a very dark feedback view: the dimmed grayscale camera image with a
  barely visible dark brown skeleton on each person (head, shoulders, upper arms, hips and
  thighs; no forearms or shins, which jump around the most). No numbers or texts, so nothing
  distracts from the movie.
* **Movie screen (HDMI/beamer)**: a transparent, click-through overlay on top of *any*
  player (browser streaming, VLC, Kodi, …). With several people the screen is split into equal
  vertical slices in seating order, and each slice dims on its own.

## Two setups

Moving Movies comes in two versions. Both count the same exercises and dim the movie the
same way; they differ in which device watches the sofa.

**A webcam on the computer (Moving Movies).** The computer that plays the movie also
watches the viewers, with its built-in or a USB webcam. Its own screen shows the dark
feedback, and the movie runs on the TV or beamer. Take this one if the computer can stand
in front of the TV, facing the sofa.

![Seen from the side: viewers on a sofa, a TV set on the right, and the laptop on a stool in front of the TV, its camera looking at the viewers and an HDMI cable to the TV](docs/setup_tv.svg)

**A phone in front of the sofa (Moving Movies Dimmer).** A phone (or tablet) on a small
stand watches the viewers, finds their poses in its browser, and shows them the feedback.
The computer that plays the movie only dims it. You pair the two once, by scanning the QR
code the computer shows, and they talk over the Wi-Fi from then on. The phone needs no app,
only its browser. Take this one if the computer is somewhere else: next to the TV, behind
the sofa, or plugged into a beamer.

![Seen from the side: viewers on a sofa, a phone on a small tripod in front of them looking at them, a computer that shows a QR code to pair the phone and dims the movie on the TV over HDMI, and the Wi-Fi link between the phone and the computer](docs/setup_phone.svg)

Download the zip for the computer's system from the
[releases](https://github.com/dinamika-games/moving-movies/releases), unzip it and run it:

| Setup | Zip | Start |
|-------|-----|-------|
| Webcam on the computer | `moving-movies-<version>-<platform>.zip` | `MovingMovies` (`MovingMovies.app` on macOS) |
| Phone in front of the sofa | `moving-movies-dimmer-<version>-<platform>.zip` | `MovingMovies.Dimmer` (`MovingMovies Dimmer.app` on macOS) |

`<platform>` is `windows-x86_64`, `macos-arm64` (Macs with Apple silicon), `macos-x86_64`
(Intel Macs) or `linux-x86_64`. The Dimmer is much smaller: it carries no pose models, because the
phone finds the poses.

## Exercises

All exercises are done seated. Any of them counts, and you can mix them.

![The exercises as stick figures: arm lift or pull-up, wing flap, arm stretch, head left and right, knee lift, leg stretch and crunch](docs/exercises.svg)

| Exercise | How it is recognised | Counts as |
|---|---|---|
| Arm stretch (inside → out) | wrists go from close together (< 1.3 shoulder widths apart) to wide apart (> 2.3) and back | 1 rep |
| Arm raise / pull-up | elbow lifts a quarter torso length above its resting height and comes back (it need not reach the shoulder); or the wrist goes overhead (0.5 torso lengths above the shoulder) and back to about shoulder height or lower | ½ rep per arm |
| Wing flap / lateral raise | elbow rises from hanging (or resting) to about shoulder height and back, relative to the upper-arm length; works from the front, 45° and the side | ½ rep per arm |
| Knee raise | knee rises 0.2 torso lengths above its own resting height (or 0.25 relative to the hips) and comes back down; only the knee needs to be visible | 1 rep per leg |
| Leg stretch (theraband) | ankles rise towards knee height (0.35 torso lengths above rest) and come back down, both legs together | 1 rep |
| Crunch / sit-up | shoulders drop a quarter torso length below their upright height (or come a quarter of the way down to the hips) and come back up; front, 45° or side | 1 rep |
| Head / neck left and right | the head turns, shifts sideways or tilts an ear towards a shoulder (nose 0.12 shoulder widths from its resting place, or the eye line slanted) and comes back | ½ rep per side |

Resting poses are learned on the fly (rolling 30 s percentile), so there is no calibration
step.

**Hidden arms or legs are fine.** Each exercise only needs its own keypoints. The arm
stretch needs the wrists; arm raises and wing flaps need an elbow and its shoulder; knee raises need a knee and the hips or
shoulders; leg stretches need a knee and its ankle, on one leg or both; the neck needs the
nose and both shoulders (or both eyes). Body size is learned
per person from whatever is visible (torso, shoulder width, hip width or shin length), so
legs alone or arms alone are enough. Keypoints are smoothed with a
[1€ filter](https://gery.casiez.net/1euro/): little jitter while sitting still, little lag
when moving. A keypoint that flickers in and out of view for single frames is filtered out
as well.

**Too little visible = nobody.** The nose and both shoulders are always enough (the neck can
exercise). Otherwise a detection only counts as a person if at least 5 keypoints
are visible *and* at least one exercise can be measured from them. Otherwise it is ignored
completely, as if nobody were there. The person gets no slice, and if nobody qualifies the
whole screen fades as in an empty room. Ignored detections are drawn faintly in grey on the
feedback screen, so you can see why someone is not counted. The same rule drops partial false
detections (a head peeking in, a coat on a chair).

A repetition only counts after the resting pose has been seen, so holding a pose or
fidgeting earns nothing.

## Brightness

* Each repetition adds **7 s** of full brightness, banked up to **15 s**: moving steadily
  fills the bank a bit faster than it empties. With the fade-out below, the movie is dark
  about 20 s after the last movement.
* The feedback screen shows the bank as a dim grey ring of 36 segments on each person's
  chest, with their seat number inside. It glides smoothly as the bank fills and empties.
* A newly detected person starts with a full bank.
* When the bank is empty, the slice fades linearly over **6 s** down to **5 %**.
* The next repetition brings it back to full brightness within **1 s**.
* If nobody is detected, the whole screen fades. Someone who leaves keeps their slice for
  30 s, then the others take over the space.

All timings, thresholds, the minimum number of visible keypoints (`MinVisibleKeypoints`) and
the 1€ filter parameters (`SmoothingMinCutoff`, `SmoothingBeta`) are in the settings file
(see below).

## Running

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download) to build it. How to set up
a development machine (Git LFS, submodules, libdatachannel) is in
[CONTRIBUTING.md](CONTRIBUTING.md).

```bash
dotnet run --project src/MovingMovies.App                       # the app
dotnet run --project src/MovingMovies.App -- --verbose          # … with a status log in the console
dotnet run --project src/MovingMovies.App -- --bright-feedback  # … skeleton and rings drawn bright, to record the README GIF
dotnet run --project src/MovingMovies.App -- --list-cameras     # cameras and their modes
dotnet run --project src/MovingMovies.App -- --test-camera      # 8 s camera check without windows
```

On the **first start** the settings dialog opens by itself. The camera and screens you choose
are saved. On later starts they are reused if they are still connected. If one is missing,
the settings dialog opens again and says which one.

The pose models are part of the repository (Git LFS, see [models/](models/README.md)) and of
every build. The app never downloads anything and works fully offline. After cloning, make
sure the real model files are there and not just LFS pointers:

```bash
git lfs install && git lfs pull
```

Settings live in:

* Linux: `~/.config/MovingMovies/`
* macOS: `~/.config/MovingMovies/`
* Windows: `%APPDATA%\MovingMovies\`

To build stand-alone versions (no .NET needed on the target machine):

```bash
dev/publish.sh                    # or: dev/publish.ps1  → publish/<rid>/
dev/publish.sh osx-arm64          # just one platform
dev/package.sh 1.0.0 linux-x64    # release zips of both apps → dist/ (what the release workflow runs;
                                  # needs libdatachannel built for each platform, see CONTRIBUTING.md)
```

### Running Moving Movies Dimmer

Build libdatachannel once (see [CONTRIBUTING.md](CONTRIBUTING.md)), then:

```bash
dotnet run --project src/MovingMovies.Dimmer                    # pair (or resume the last pairing) and wait for the phone
dotnet run --project src/MovingMovies.Dimmer -- --new-pairing   # forget the pairing, make a new one
dotnet run --project src/MovingMovies.Dimmer -- --headless      # no window, no dimming: QR code, link and brightness in the terminal
dotnet run --project src/MovingMovies.Dimmer -- --record session.jsonl --verbose
```

The window shows a QR code to scan with the phone, and the same link with a *Copy* button,
to send it to the phone instead (WhatsApp, e-mail, …). Once the phone is connected, the
window turns to the **dimming**: who the phone sees (seat, energy, repetitions, how bright
their slice is), the **screen to dim** (*Show seats* shows the seats on it for a few
seconds), how dark the movie gets at its darkest, after how long without moving it starts
to dim, how long it fades, and *Pause dimming* (the movie stays bright, nobody's energy runs
down). They apply at once and are saved. *Show pairing* brings the QR code back. Without
poses from the phone, nothing is dimmed: a phone that runs out of battery doesn't punish
anybody. Closing the window quits the dimmer.

The dimmer pairs only once. The pairing is saved in `dimmer-pairing.json` next to the
settings (the Dimmer's own settings are in `dimmer-settings.json`), readable only by the
user, and replaced atomically. After a restart or a crash the phone connects again with the
same link (as long as the computer keeps its address on the network; otherwise the dimmer
shows a new link). The link isn't tied to a phone: if the phone dies, open the same link on
another one. *New pairing* makes a new code, and the old link stops working on every phone.
Only one phone is connected at a time, and only one dimmer runs at a time per user (a second
one says so and quits). Anybody with the link can connect, so send it only to yourself.

**On the phone**, scan the code (or open the link) in Chrome, Samsung Internet or another
recent browser. The page asks for the camera; allow it, put the phone on its stand facing
the sofa, and press *Start*. The first start downloads the pose models (about 40 MB) and
keeps them for the next time. The phone shows the dark feedback (skeletons, and a ring
with each person's energy), while the computer dims the movie. Keep the phone plugged in:
finding poses all evening drains the battery. The page keeps the screen on while it runs.
The phone keeps the link: if the connection drops (the Wi-Fi, a restarted dimmer), it
connects again by itself, and opening the page again later (or reloading it) connects to
the same computer. After a *New pairing*, scan the new QR code.

The phone's page (the *recorder*) is served from GitHub Pages at
`https://dinamika-games.github.io/moving-movies/recorder/v1/`; see
[web/recorder/README.md](web/recorder/README.md) for running it locally.

### Continuous integration and releases

* `.github/workflows/ci.yaml` runs on every pull request and every push to `main`: the
  formatting check (`dotnet format whitespace --verify-no-changes`), then build and tests on
  Linux, Windows, macOS on Apple Silicon and on Intel, and a dry run of the packaging.
* `.github/workflows/native.yaml` builds libdatachannel (with Mbed TLS) for the Dimmer on
  each of these platforms, for both other workflows; the result is cached until a
  submodule or `native/libdatachannel/build.sh` changes. With it, the Dimmer's loopback
  tests run on every platform (and fail rather than skip if it is missing).
* `.github/workflows/publish.yaml` runs when a GitHub release is published (tag `v1.2.3`):
  it tests, packages single-file, self-contained builds of both apps for Linux, Windows and
  macOS (Apple Silicon and Intel) with the license and the third-party notices, and
  attaches them to the release: `moving-movies-1.2.3-<platform>.zip` with the models, and
  `moving-movies-dimmer-1.2.3-<platform>.zip` with libdatachannel. The macOS zips hold
  `MovingMovies.app` (with the camera permission text) and `MovingMovies Dimmer.app` (with
  the local network permission text); the organization's shared workflow signs and
  notarizes them and replaces the unsigned zips. Started by hand without
  a tag, it only uploads the packages as workflow artifacts.
* `.github/workflows/pages.yaml` deploys the phone's page (`web/recorder/`) to GitHub Pages
  on every push to `main` that touches it: every version at `recorder/vN/`, the older ones
  built from the tags `recorder-vN` (see [web/recorder/README.md](web/recorder/README.md)).
  CI runs its tests (`npm test`) next to the .NET ones.
* All of them restore the Git LFS models from a cache to spare the LFS bandwidth quota.

If you start a framework-dependent build directly (not through `dotnet run`) and .NET 10 is
installed in your home directory, set `DOTNET_ROOT=$HOME/.dotnet`.

### Buttons and the settings dialog

Everything is done with the buttons in the top-right corner of the feedback window. The
underlined letter of each button is an optional keyboard shortcut:

* **Pause** (P): everything bright, for parents. Shows **Resume** while paused.
* **Hide camera** (H): hides the dimmed camera image.
* **Full screen** (F).
* **Quit…** (Q or Esc) asks "Do you really want to quit?". Pressing **Esc twice** quits.
  Closing the window asks too, so a stray click cannot end the program.
* **Settings…** (S) opens the settings dialog:
  * **Camera**: any connected webcam.
  * **Dim this screen**: the movie screen to dim (default: the first non-primary screen; with
    a single screen, that one).
  * **Feedback**: where the dark feedback view goes:
    * **on another screen** (usually the laptop);
    * **on the movie screen**, small and very faint (20 % opacity, setting
      `FeedbackOnMovieScreenOpacity`) in the bottom-right corner;
    * **hidden**, the default with a single screen.

    In the last two cases the window with the buttons is minimized once the settings close;
    restore it from the taskbar to pause, change the settings or quit.
  * **Pose model**: RTMO-t (fast, default) or RTMO-s (more accurate, about 3× slower).
  * Mirroring, the camera image, and its brightness.

  Changes apply immediately. While the dialog is open, the movie screen shows the seat slices
  with their numbers, which helps to check the seating order.

## Setup tips

* With a **TV set**, put the laptop on a stool or low table in front of the TV, below its
  picture, with the screen and camera turned towards the sofa, and connect it to the TV with
  HDMI. The laptop screen then shows the dark feedback, the TV the movie.
* **Aim the camera** so that everyone is in the picture from the head down to the elbows at
  least, better to the knees: with only heads and shoulders in view, just the neck exercise
  counts. Tilt the laptop screen until the shoulders are well above the bottom edge.
* The camera has to see **knees and ankles** for the leg exercises and **elbows** (wrists for
  the arm stretch) for the arm exercises. If something hides one of them (laptop lid, table,
  blanket), the other exercises still count.
* **A little light** helps: in a very dark room the elbows and knees drop out first, and
  when the movie fades, the room gets darker too. A small lamp is enough.
* Keep **Mirror** on when the camera and the movie screen both face the sofa (the usual case).
  Then the person sitting on the left gets the left part of the screen.
* Play the movie in **borderless/browser full screen**. On Windows, players in *exclusive*
  full-screen mode can cover the overlay.
* **Dark rooms.** The camera may slow down in the dark to expose each frame longer: in a dark
  living room ~8 fps instead of 30 fps of nearly black frames (setting `DynamicFrameRate`,
  on by default; Linux sets it explicitly, because the camera remembers the last value). The
  pose tracking keeps up with whatever the camera delivers. Dark frames are additionally brightened
  with a gamma curve before pose estimation (setting `AutoBrightnessTarget`, mean brightness
  0–255; 0 = off).
* The capture resolution is chosen for a wide field of view and the frame rate, not for detail:
  frames are decoded at reduced size (~480 px wide), close to the model's input.

### With a phone (Moving Movies Dimmer)

* **The same Wi-Fi.** The phone and the computer must be on the same network: no server on
  the internet passes the poses on, they go straight from the phone to the computer.
* **Guest networks** often keep their devices apart ("client isolation"), so the phone
  can't reach the computer: the phone page then says it can't reach the movie computer. Use
  the home network, or the phone's hotspot for both. A VPN on either device can do the same.
* **The firewall question on the first start.** Windows asks whether to allow Moving
  Movies Dimmer on networks (allow it for private networks), and macOS, if its firewall is
  on, whether to accept incoming connections (accept them). If you said no by mistake,
  allow the app in the firewall settings. The dimmer listens on UDP port 50000 (`--port`).
* **Place the phone** about 2–3 m from the sofa, at about chest height of the seated
  viewers, upright or sideways: the tips for the camera above apply to the phone too.
  Turning the phone starts over with the people, which takes a few seconds.
* **Slower than a webcam.** A mid-range phone finds the poses about 4–5 times a second
  (a webcam on a laptop about 30). That is enough for the exercises, but they count a
  moment later.

### Platform notes

* **Linux camera**: the app captures MJPEG with its own small V4L2 code, following Godot's
  camera feed, because the cross-platform capture library (FlashCap) cannot set the frame rate.
  Cameras without MJPEG fall back to FlashCap at the driver's default frame rate.
* **Linux under Wayland** (e.g. GNOME): the overlay runs through XWayland, and GNOME 42 with
  XWayland 22 ignores the click-through of X11 windows. There the overlay steps aside as soon
  as the mouse moves over the movie screen and comes back 3 s later, so the windows below
  can be clicked; keyboard focus stays with them. Newer desktops may honour the
  click-through: try `MOVING_MOVIES_OVERLAY=click-through` (or force the old way with
  `step-aside`) in the environment of either app.
* **Linux**: Avalonia runs on X11 (XWayland under a Wayland session). The overlay is an
  override-redirect X window with an empty input shape, so it stays above full-screen players
  and lets clicks through. Under GNOME Wayland, X11 windows normally cannot stay above
  Wayland-native full-screen windows. If the overlay disappears behind a full-screen player,
  start the player via XWayland (e.g. `MOZ_ENABLE_WAYLAND=0 firefox`, `mpv --gpu-context=x11egl`)
  or use an X11 session.
* **macOS**: the overlay sets `ignoresMouseEvents`, the screen-saver window level and
  "join all Spaces / full-screen auxiliary", so it shows over full-screen apps. The release
  packages hold a signed and notarized `MovingMovies.app`, which asks for camera permission
  on first start. A build from `dev/publish.sh` is a plain folder: start it from
  Terminal, which then asks for the permission.
* **Intel Macs** (`osx-x64`) are supported because ONNX Runtime is pinned to 1.23.2, the last
  release that ships a native library for them. Do not upgrade it without checking that
  `runtimes/osx-x64` is still in the package.
* **Windows**: the overlay uses `WS_EX_TRANSPARENT | WS_EX_LAYERED | WS_EX_NOACTIVATE`.

## Project layout

Two apps share one engine. Moving Movies (the webcam on the computer) needs the camera and
the pose models; Moving Movies Dimmer (a phone as the camera) needs neither, so its users
don't download the models or ONNX Runtime.

```
src/MovingMovies.Core        exercises, tracking, seat layout, brightness, settings, pose types, smoothing
                             (no native libraries)
src/MovingMovies.Vision      the camera (FlashCap, V4L2) and the pose models (RTMO, RTMPose-t on ONNX Runtime)
src/MovingMovies.Ui          shared Avalonia parts: dimming overlay and its per-OS code, feedback view,
                             settings dialog
src/MovingMovies.App         Moving Movies, the webcam app (Core + Vision + Ui): pose worker, feedback window
src/MovingMovies.Dimmer      Moving Movies Dimmer (in progress; Core + Ui): pairing window (QR code, link),
                             the phone's poses over WebRTC (libdatachannel) into the engine
src/MovingMovies.Cli         developer tool (Core + Vision): `pose IMAGE [model]`, `follow IMAGE [model]`,
                             `blur-faces DIR`
web/recorder/                the phone's page for the Dimmer (plain JavaScript, ONNX Runtime Web): the camera,
                             the poses, WebRTC to the dimmer, the feedback; `npm test`
models/                      bundled RTMO and RTMPose-t pose models (Git LFS)
third-party/libdatachannel   WebRTC library for the Dimmer (git submodule, pinned to a release)
third-party/mbedtls          its DTLS (git submodule, 3.6 LTS), linked in statically
native/libdatachannel/       build.sh: builds it into artifacts/native/<rid>/ (see CONTRIBUTING.md)
tests/MovingMovies.Core.Tests    exercises, tracking, brightness, settings (synthetic poses)
tests/MovingMovies.Vision.Tests  the bundled models on a sample photo, following, the camera
tests/MovingMovies.Dimmer.Tests  pairing code and store, protocol, and a loopback phone over libdatachannel
dev/                         publish.sh / publish.ps1 (local builds), package.sh (release zips), macos/ (Info.plists),
                             build-pages.sh (the Pages site), diagrams/ (the SVGs in docs/),
                             recording/ (the GIF of this README)
docs/                        the GIF (Git LFS) and the diagrams of this README
.github/workflows/           ci.yaml (checks on every push), publish.yaml (release packages, notarization),
                             native.yaml (libdatachannel on each platform),
                             pages.yaml (the recorder on GitHub Pages)
```

```bash
dotnet test
(cd web/recorder && npm test)
dotnet run --project src/MovingMovies.Cli -- pose photo.jpg      # prints keypoints, writes photo.jpg.pose.png
python3 dev/diagrams/make_diagrams.py                             # redraws docs/*.svg
```

### The GIF of this README

Record only people who agreed (for children, their parents too), and never commit the
recordings themselves. On GNOME (Wayland), with the app started with `--bright-feedback` and
a free "movie" on the movie screen (see `dev/recording/make_gif.sh`), record both screens at
once, then cut the GIF out of them with the faces blurred a little:

```bash
python3 dev/recording/record_screen.py ~/Videos/feedback.mkv 100 eDP-1 &
python3 dev/recording/record_screen.py ~/Videos/movie.mkv 100 HDMI-2
FEEDBACK_CROP=920:610:24:24 BLUR_FACES=1 \
  dev/recording/make_gif.sh ~/Videos/feedback.mkv ~/Videos/movie.mkv docs/moving-movies.gif "12 20" "59 65" "77 85"
```

### Pose models: RTMO finds, RTMPose-t follows

Like the Dinamika games, the app combines two models:

* **RTMO** (one-stage, ~70 ms for RTMO-t on an i7-6600U) finds every person in the whole
  picture. It runs in the background about **every 0.25 s**.
* **RTMPose-t** (top-down, ~13–20 ms per person) follows each found person on **every frame**,
  looking only at the box around their previous pose.

Running RTMO alone on every frame capped the app at ~10 fps. Now the camera sets the pace
(up to 30 fps with one or two people on this laptop; in a dark room the camera itself slows
down to ~8 fps to expose longer). Each detection re-centres the followed persons, starts
following newcomers, and drops a person no detection confirmed for 2 s, so a box cannot get
stuck on a cushion. A small tracker (box overlap plus centre distance) keeps identities for
the seats.

The `follow` command of the CLI compares both models and times them:
`dotnet run --project src/MovingMovies.Cli -- follow IMAGE`.

The RTMO and RTMPose models are © OpenMMLab, Apache-2.0. They are bundled unmodified in `models/`.
