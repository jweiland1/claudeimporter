// Reads a "game folder" made by the desktop Robot Importer (robotfile.urdf plus
// the unitycomp_N.stl files it names) and saves it among the game's own robots.
//
// The game keeps its files in IndexedDB through Emscripten's IDBFS: one record per
// file or folder, keyed by full path. A robot is a folder under ROBOTS holding the
// URDF as text and each STL as base64 text, which is also what the game writes when
// you press Save in its importer. It reads them all when it starts.

const DB = '/idbfs', DB_VERSION = 21, STORE = 'FILE_DATA'; // fixed by Emscripten
const ROBOTS = '/idbfs/robotsimulator/robots';
const FOLDER_MODE = 0o40777, FILE_MODE = 0o100666;

/** All files under a drag-and-drop, including the contents of dropped folders. */
export async function droppedFiles(dataTransfer) {
  const entries = [...dataTransfer.items].map(i => i.webkitGetAsEntry?.()).filter(Boolean);
  const files = [];
  const walk = async (entry) => {
    if (entry.isFile) {
      const file = await new Promise((ok, fail) => entry.file(ok, fail));
      files.push({ file, path: entry.fullPath });
      return;
    }
    const reader = entry.createReader();
    for (;;) { // readEntries returns the folder in batches
      const batch = await new Promise((ok, fail) => reader.readEntries(ok, fail));
      if (!batch.length) break;
      for (const e of batch) await walk(e);
    }
  };
  for (const e of entries) await walk(e);
  return files;
}

/** Files from an <input type="file" webkitdirectory>. */
export function pickedFiles(input) {
  return [...input.files].map(file => ({ file, path: file.webkitRelativePath || file.name }));
}

/** Checks the folder and returns { name, urdf, wheels, parts: [{ name, file }] }. Throws an Error fit to show the player. */
export async function readGameFolder(files) {
  const folder = (path) => path.slice(0, path.lastIndexOf('/') + 1);
  const urdfs = files.filter(f => f.file.name.toLowerCase() === 'robotfile.urdf');
  if (!urdfs.length) throw new Error('No robotfile.urdf in there. Choose the folder the Robot Importer app saved (its name ends in "game folder").');
  if (urdfs.length > 1) throw new Error('That folder holds more than one robot. Choose just one robot\'s game folder.');

  const urdf = await urdfs[0].file.text();
  const doc = new DOMParser().parseFromString(urdf, 'application/xml');
  const robot = doc.querySelector('robot');
  if (doc.querySelector('parsererror') || !robot) throw new Error('robotfile.urdf is damaged. Export the robot again.');

  const here = new Map(files.filter(f => folder(f.path) === folder(urdfs[0].path)).map(f => [f.file.name, f.file]));
  // Wheels are links without a mesh: the game draws those itself. Every other link needs its STL.
  const wheels = new Set([...robot.querySelectorAll('joint')].filter(j => j.querySelector('wheel'))
    .map(j => j.querySelector('child')?.getAttribute('link')));
  const links = new Set([...robot.querySelectorAll('link')].map(l => l.getAttribute('name')));
  robot.querySelectorAll('joint > child').forEach(c => links.add(c.getAttribute('link')));
  const needed = [...links].filter(l => l && !wheels.has(l)).map(l => l + '.stl');
  const missing = needed.filter(n => !here.has(n));
  if (!needed.length) throw new Error('robotfile.urdf has no robot parts in it. Export the robot again.');
  if (missing.length) throw new Error(`Missing ${missing.join(', ')}. Choose the whole game folder, not single files.`);

  return {
    name: cleanName(robot.getAttribute('name')),
    urdf,
    wheels: wheels.size,
    parts: needed.map(name => ({ name, file: here.get(name) })),
  };
}

/** The game uses the name as a folder name. */
export function cleanName(name) {
  return (name || '').replace(/[\\/:*?"<>|.\x00-\x1f]+/g, ' ').replace(/\s+/g, ' ').trim().slice(0, 40).trim() || 'My Robot';
}

/** Names of the robots already in the game. */
export async function savedRobots() {
  const keys = await withFiles('readonly', files => files.getAllKeys());
  const names = keys.filter(k => k.startsWith(ROBOTS + '/')).map(k => k.slice(ROBOTS.length + 1).split('/')[0]);
  return [...new Set(names)];
}

/** The picture the game took of a saved robot, as a URL for an <img>, or null. */
export async function robotPicture(name) {
  const file = await withFiles('readonly', files => files.get(`${ROBOTS}/${name}/thumbnail.png`));
  return file?.contents?.length ? URL.createObjectURL(new Blob([file.contents], { type: 'image/png' })) : null;
}

/** Saves the robot under this name, replacing any robot that has it. */
export async function saveRobot({ urdf, parts }, name) {
  const text = new TextEncoder();
  const contents = { 'robotfile.urdf': setName(urdf, name) };
  for (const p of parts) contents[p.name] = text.encode(base64(new Uint8Array(await p.file.arrayBuffer())));

  const timestamp = new Date();
  const home = `${ROBOTS}/${name}`;
  await withFiles('readwrite', files => {
    files.delete(IDBKeyRange.bound(home + '/', home + '/\uffff'));
    for (const path of [ROBOTS.slice(0, ROBOTS.lastIndexOf('/')), ROBOTS, home]) {
      files.put({ timestamp, mode: FOLDER_MODE }, path);
    }
    for (const [file, bytes] of Object.entries(contents)) {
      files.put({ timestamp, mode: FILE_MODE, contents: bytes }, `${home}/${file}`);
    }
  });
}

/** Moves a saved robot's files, picture included, to a new name. */
export async function renameRobot(from, to) {
  const old = `${ROBOTS}/${from}`, home = `${ROBOTS}/${to}`;
  const inside = IDBKeyRange.bound(old + '/', old + '/\uffff');
  await withFiles('readwrite', files => {
    files.get(old).onsuccess = e => files.put(e.target.result ?? { timestamp: new Date(), mode: FOLDER_MODE }, home);
    files.openCursor(inside).onsuccess = e => {
      const at = e.target.result;
      if (!at) { files.delete(inside); files.delete(old); return; }
      const record = at.value;
      if (at.key === old + '/robotfile.urdf') record.contents = setName(new TextDecoder().decode(record.contents), to);
      files.put(record, home + at.key.slice(old.length));
      at.continue();
    };
  });
}

export async function deleteRobot(name) {
  const home = `${ROBOTS}/${name}`;
  await withFiles('readwrite', files => {
    files.delete(IDBKeyRange.bound(home + '/', home + '/\uffff'));
    files.delete(home);
  });
}

/** The game shows the name inside the URDF. */
function setName(urdf, name) {
  const doc = new DOMParser().parseFromString(urdf, 'application/xml');
  doc.querySelector('robot').setAttribute('name', name);
  return new TextEncoder().encode(new XMLSerializer().serializeToString(doc));
}

function base64(bytes) {
  let text = '';
  for (let i = 0; i < bytes.length; i += 0x8000) text += String.fromCharCode.apply(null, bytes.subarray(i, i + 0x8000));
  return btoa(text);
}

function openDb(version) {
  return new Promise((ok, fail) => {
    const open = indexedDB.open(DB, version);
    open.onupgradeneeded = () => { // the game has never run here: make what it would make
      const db = open.result;
      if (!db.objectStoreNames.contains(STORE)) {
        db.createObjectStore(STORE).createIndex('timestamp', 'timestamp', { unique: false });
      }
    };
    open.onsuccess = () => ok(open.result);
    open.onerror = () => fail(open.error);
  });
}

async function withFiles(mode, action) {
  const db = await openDb(DB_VERSION).catch(e => {
    if (e.name === 'VersionError') return openDb(); // a newer build made it
    throw e;
  });
  try {
    return await new Promise((ok, fail) => {
      const tx = db.transaction(STORE, mode);
      const request = action(tx.objectStore(STORE));
      tx.oncomplete = () => ok(request?.result);
      tx.onerror = tx.onabort = () => fail(tx.error);
    });
  } finally {
    db.close();
  }
}
