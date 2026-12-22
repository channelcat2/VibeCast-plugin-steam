// The picture on the home page, drawn with VibeCast's tools/tiles/tiles.py: tiles.py ..\VibeCast-plugin-steam\tools\tile.js ..\VibeCast-plugin-steam\tile
// The mark and the name lie over the left half, so what matters is at the right.

SCENES.steam = () => { // Islands in the evening sky, and a controller to go there.
  const island = (x, y, s, top, o = 1) => `<g transform="translate(${x} ${y}) scale(${s})" opacity="${o}"><path d="M-40 0Q-34 16 -20 20 -14 38 -2 46 8 34 16 22 34 16 40 0Z" fill="${lin(["#2b5f8c", "#0c2543"])}"/><path d="M-42 1Q-30 -9 -6 -8 22 -10 42 1 20 8 0 6 -24 8 -42 1Z" fill="${lin(["#9ff0d8", "#2f9fa8"])}"/>${top}</g>`;
  const tree = (x, h) => `<path d="M${x} ${-5 - h}L${x + h * .32} -5H${x - h * .32}Z" fill="#0f4a5c"/><path d="M${x} ${-5 - h}L${x + h * .32} -5H${x}Z" fill="#1c7280"/>`;
  const tower = `<path d="M-7 -5V-34H7V-5Z" fill="#dff3ff"/><path d="M1 -5V-34H7V-5Z" fill="#9cc7e4"/><path d="M-10 -33L0 -50 10 -33Z" fill="#ff8a5c"/><rect x="-2" y="-25" width="4" height="7" rx="2" fill="#ffd98a"/><path d="M0 -50V-58L9 -55 0 -52Z" fill="#ffd98a"/>`;
  const cloud = (x, y, w, o) => `<path d="M${x} ${y}h${w}a5 5 0 0 0 0 -10h${-w * .3}a5 5 0 0 0 0 -8h${-w * .35}a5 5 0 0 0 0 8h${-w * .2}a5 5 0 0 0 0 10Z" fill="#e6f8ff" opacity="${o}"/>`;
  const dot = (x, y, c) => `<circle cx="${x}" cy="${y}" r="5.600" fill="${c}"/><circle cx="${x - 1.500}" cy="${y - 1.800}" r="1.700" fill="#fff" opacity=".6"/>`;
  const stick = (x, y) => `<circle cx="${x}" cy="${y}" r="13" fill="#071627"/><circle cx="${x}" cy="${y - 2}" r="10" fill="${lin(["#4a6f92", "#1a3350"])}"/><circle cx="${x}" cy="${y - 2}" r="6.500" fill="#1d3a59"/>`;
  return {
    back: all(lin(["#0b1a33", "#123a6b", "#1f6ba6", "#57b9dc"], 0, 0, .45, 1)) + stars(23, 90, L, R, T, 110) + glow(262, 120, 170, "#bff4ff", .7)
      + `<circle cx="292" cy="44" r="21" fill="${lin(["#f4fdff", "#a9def0"])}"/><circle cx="285" cy="39" r="4" fill="#8fcbe2" opacity=".6"/><circle cx="299" cy="50" r="5.500" fill="#8fcbe2" opacity=".5"/>`
      + cloud(140, 74, 54, .3) + cloud(276, 96, 60, .4) + cloud(60, 176, 80, .3) + island(158, 66, .42, tree(-14, 22) + tree(12, 30), .85) + island(232, 70, .92, tower + tree(-24, 22) + tree(22, 26) + tree(31, 17)),
    front: `<g transform="translate(262 172) rotate(-9)"><path d="M-62 -34Q-30 -43 0 -39 30 -43 62 -34 78 -8 84 34 82 56 64 50 48 40 38 22H-38Q-48 40 -64 50 -82 56 -84 34 -78 -8 -62 -34Z" fill="#020a16" opacity=".55" filter="${blur(7)}" transform="translate(0 9)"/>
      <path d="M-58 -36Q-46 -48 -28 -42L-26 -34H-60ZM58 -36Q46 -48 28 -42L26 -34H60Z" fill="#16304d"/>
      <path d="M-62 -34Q-30 -43 0 -39 30 -43 62 -34 78 -8 84 34 82 56 64 50 48 40 38 22H-38Q-48 40 -64 50 -82 56 -84 34 -78 -8 -62 -34Z" fill="${lin(["#3f6d99", "#1b3a5c", "#0b1c33"])}"/>
      <path d="M-62 -33Q-30 -42 0 -38 30 -42 62 -33" fill="none" stroke="#bdeaff" stroke-opacity=".8" stroke-width="1.800" stroke-linecap="round"/>
      <path d="M-49 -25h8v7h7v8h-7v7h-8v-7h-7v-8h7Z" fill="#0a1a2e"/>${stick(-23, 8)}${stick(23, 8)}
      ${dot(45, -26, "#ffd05c")}${dot(45, -4, "#58d98b")}${dot(34, -15, "#4fb7f5")}${dot(56, -15, "#ff6f61")}
      <circle cx="0" cy="-20" r="6" fill="#0a1a2e"/><circle cx="0" cy="-20" r="3.600" fill="#8fe9ff"/><rect x="-17" y="-22" width="7" height="3.400" rx="1.700" fill="#0a1a2e"/><rect x="10" y="-22" width="7" height="3.400" rx="1.700" fill="#0a1a2e"/></g>`,
  };
};
