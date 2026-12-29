# Relax videos

The app shows every `*.mp4` file in this folder as a relax video.

**Add a video:** put the file here and push to `master`. The website workflow creates `videos.json` (the list the app reads).

- File name: only letters, digits, `_` and `-`, e.g. `video_campfire.mp4`
- Format: MP4 (H.264), looped, played muted; keep it around 10 MB
- Titles (optional): add an entry to `info.json`. Without it the title is taken from the file name (`video_campfire` → "Campfire").
- **Replace a video:** overwrite the file. **Remove a video:** delete the file.

Only publish videos you have the rights to.
