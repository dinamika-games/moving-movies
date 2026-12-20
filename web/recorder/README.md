# The recorder

The phone's page for Moving Movies Dimmer. The phone stands in front of the sofa. The page
finds the people's poses with the camera and the pose models (ONNX Runtime Web), and sends
them to the dimmer on the computer over WebRTC. It draws the feedback (skeletons, and a
ring with each person's energy) from the state the dimmer sends back. The dimmer is
`src/MovingMovies.Dimmer`; it shows the QR code that opens this page.

It is plain JavaScript (ES modules), without a build step or dependencies. It is served from
GitHub Pages at `https://dinamika-games.github.io/moving-movies/recorder/v1/`
(`.github/workflows/pages.yaml`).

```
index.html, main.js      the page: pairing, start, panel, wake lock, reconnecting
pairing.js               the pairing code in the URL fragment → the dimmer's offer
connection.js            the WebRTC connection (data channel, token, pings)
protocol.js              the messages to and from the dimmer, PROTOCOL_VERSION
camera.js, vision.js     the camera, and the pose workers it feeds
pose/                    the pose workers: RTMO finds people, RTMPose-t follows them;
                         frames.js turns the frames upright
tilt.js                  how the phone is held (the gravity sensor)
feedback.js              the drawing
coi-sw.js                a service worker that makes the page cross-origin isolated
                         (threads for ONNX Runtime), as GitHub Pages can't send the headers
fetch-ort.sh             puts ONNX Runtime Web into ort/
build.sh                 the deployable folder: the page, the models, ONNX Runtime Web
test/                    npm test (Node 22+): pairing code, protocol, frame turning, tilt
dev/pose-test.html       developer page: the poses of an image, to compare with the C# CLI
```

## Running it locally

Browsers give the camera only to secure pages: `https://`, or `http://localhost`. Build it
and serve it:

```bash
web/recorder/build.sh /tmp/site/recorder/v1          # needs the models (git lfs pull)
python3 -m http.server 8123 -d /tmp/site
dotnet run --project src/MovingMovies.Dimmer -- --base-url http://localhost:8123/recorder/v1/
```

The dimmer's link then opens your build. On the computer itself (Chrome's fake camera:
`--use-fake-device-for-media-stream --use-file-for-fake-video-capture=video.y4m`), open the
link as it is. On an Android phone, connect it over USB and forward the port in
`chrome://inspect` → *Port forwarding* (8123 → `localhost:8123`); the phone's
`http://localhost:8123` is then your computer and counts as secure. Send the link to the
phone with the *Copy* button. The WebRTC connection itself still goes over the Wi-Fi.

URL parameters for trying things out are listed at the top of `main.js`.

## Versions

The recorder and the dimmer speak a protocol with a version:
* `PROTOCOL_VERSION` in `protocol.js`;
* `PairingCode.Version` in the dimmer (a test checks that the two match);
* the first byte of the pairing code.

Each version of the recorder is served at its own URL, `…/recorder/vN/`, and the dimmer's
QR code points to the version it speaks. So a dimmer that was installed a year ago keeps
working after the page has moved on.

Changes that keep the protocol (fixes, the drawing, the pose models) go to `main` and are
deployed to the current version in place. A change that breaks the protocol (a message
that older dimmers don't understand, a different pairing code) starts a new version:

1. Tag the last commit of the old version and push the tag, before the change lands:
   `git tag recorder-v1 <commit> && git push origin recorder-v1`. The Pages workflow builds
   every older version from its tag, with the `build.sh` of that commit (keep its
   arguments, `OUT [MODELS]`).
2. Raise `PROTOCOL_VERSION` in `protocol.js` and `PairingCode.Version` in the dimmer
   together. The dimmer's default link (`PairingCode.DefaultBaseUrl`) follows.
3. Release the dimmer.

A fix for an older version goes onto a branch from its tag; then move the tag to the fix
(`git tag -f`, `git push -f origin recorder-vN`) and run the Pages workflow by hand.

The phone keeps its pairing per version (local storage, `moving-movies-pairing-vN`).
