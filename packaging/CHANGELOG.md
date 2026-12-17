## 0.3.7 - higher quality test
- 256px lobby video; 480px local preview; request 640x480 at 30 FPS.
- Adaptive JPEG quality and per-sender bandwidth limits; use 0.3.7 on every player for the new channel.

## 0.3.6 - 30 FPS test
- Request 30 FPS from the webcam in local and lobby modes.
- Cap lobby streams at 30 frames per second with a per-sender bandwidth budget; large frames can be dropped.

## 0.3.5 - lobby test
- Sample fresh camera frames on every game update; send up to 8 fps rather than 4.
- Log stream stop reasons; tolerate short network gaps without flickering.

## 0.3.4 - lobby test
- Fixed multiplayer handshake and frame size checks using remaining payload bytes after the Netcode header.
- Logs the first successful handshake and received visor frame without recording camera data.

## 0.3.3
- Projected the camera texture from the visor preview front view at a uniform scale, instead of stretching its edges.
- The 0.3.2 mesh repair, controls and wire protocol are unchanged.

## 0.3.2
- Restored eleven native visor faces between the main glass and side wings, addressing two large black gaps.
- Preserves suit materials and the stock skeleton. No changes to camera controls or the wire protocol.

## 0.3.1
- Remapped collapsed and flipped visor UV triangles.
