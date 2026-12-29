// Writes <dir>/videos.json for all mp4 files in <dir>. Optional titles and icons come from <dir>/info.json.
const fs = require('fs');
const path = require('path');
const crypto = require('crypto');

const dir = process.argv[2];
const infoFile = path.join(dir, 'info.json');
const info = fs.existsSync(infoFile) ? JSON.parse(fs.readFileSync(infoFile, 'utf8')) : {};

const videos = fs.readdirSync(dir).filter(file => file.endsWith('.mp4')).sort().map(file => {
    const name = file.slice(0, -4);
    if (!/^[A-Za-z0-9_-]{1,64}$/.test(name)) {
        throw new Error(`Invalid video file name "${file}": use only letters, digits, "_" and "-"`);
    }
    const content = fs.readFileSync(path.join(dir, file));
    return { name, size: content.length, sha256: crypto.createHash('sha256').update(content).digest('hex'), ...info[name] };
});

fs.writeFileSync(path.join(dir, 'videos.json'), JSON.stringify(videos, null, 1));
console.log(`videos.json: ${videos.length} videos`);
