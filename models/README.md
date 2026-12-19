# Pose models

The ONNX files here are stored with [Git LFS](https://git-lfs.com). Run `git lfs pull` if a
clone only has small pointer files. The app never downloads anything: without the real files
it says so and estimates no poses.

The app uses two models together: RTMO **finds** all persons in the whole picture about four
times a second (in the background), and RTMPose-t **follows** each found person on every
frame, looking only at the box around them.

| File | Model | Input | Source archive (`end2end.onnx` inside) | SHA-256 of the `.onnx` |
|---|---|---|---|---|
| `rtmo-t.onnx` | RTMO-t, body7 | 416×416 | [rtmo-t_8xb32-600e_body7-416x416-f48f75cb_20231219.zip](https://download.openmmlab.com/mmpose/v1/projects/rtmo/onnx_sdk/rtmo-t_8xb32-600e_body7-416x416-f48f75cb_20231219.zip) | `20aad6e2e42359cac1c5b4a0b2da00e29bfe91a72a782fdcf287d273a04c1b24` |
| `rtmpose-t.onnx` | RTMPose-t, body7 | 192×256 (top-down) | [rtmpose-t_simcc-body7_pt-body7_420e-256x192-026a1439_20230504.zip](https://download.openmmlab.com/mmpose/v1/projects/rtmposev1/onnx_sdk/rtmpose-t_simcc-body7_pt-body7_420e-256x192-026a1439_20230504.zip) | `a6c2f6a3896a4d51131d14d7a80a3d08b50f559af5a58a45d5b098aef510a70f` |
| `rtmo-s.onnx` | RTMO-s, body7 | 640×640 | [rtmo-s_8xb32-600e_body7-640x640-dac2bf74_20231211.zip](https://download.openmmlab.com/mmpose/v1/projects/rtmo/onnx_sdk/rtmo-s_8xb32-600e_body7-640x640-dac2bf74_20231211.zip) | `d0703d40d19f3921da51ae725402d5fdae4d2478c7442072d3101bd396f370d8` |

These are the unmodified end-to-end exports from
[MMPose](https://github.com/open-mmlab/mmpose) (RTMO with NMS included).

RTMO:

* Input: BGR float tensor `[1, 3, H, W]`, letterboxed into the top-left corner, padding 114,
  no normalisation.
* Outputs: `dets [1, N, 5]` (x0, y0, x1, y1, score) and `keypoints [1, N, 17, 3]` (COCO-17).

RTMPose-t (the same file as in the sibling games, e.g. ski-lioness):

* Input: RGB float tensor `[1, 3, 256, 192]`: the person's box padded by 1.25 and widened to
  192:256, normalised with mean (123.675, 116.28, 103.53) and std (58.395, 57.12, 57.375).
* Outputs: `simcc_x [1, 17, 384]` and `simcc_y [1, 17, 512]`, scores along x and y at
  half-pixel steps; a keypoint is the arg-max of each, its score the smaller maximum.

Body7 combines seven public datasets; check their terms before any commercial use.

License: Apache License 2.0, © OpenMMLab. See
https://github.com/open-mmlab/mmpose/blob/main/LICENSE.
