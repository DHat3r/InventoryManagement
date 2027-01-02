// Cada carácter son 9 franjas que alternan barra y espacio; 1 es ancha y 0 es angosta.
const PATTERNS: Record<string, string> = {
  '0': '000110100', '1': '100100001', '2': '001100001', '3': '101100000', '4': '000110001',
  '5': '100110000', '6': '001110000', '7': '000100101', '8': '100100100', '9': '001100100',
  A: '100001001', B: '001001001', C: '101001000', D: '000011001', E: '100011000',
  F: '001011000', G: '000001101', H: '100001100', I: '001001100', J: '000011100',
  K: '100000011', L: '001000011', M: '101000010', N: '000010011', O: '100010010',
  P: '001010010', Q: '000000111', R: '100000110', S: '001000110', T: '000010110',
  U: '110000001', V: '011000001', W: '111000000', X: '010010001', Y: '110010000',
  Z: '011010000', '-': '010000101', '.': '110000100', ' ': '011000100', '*': '010010100',
}

const WIDE = 3
const QUIET_ZONE = 10

type Bars = { width: number; bars: { x: number; width: number }[] }

/** Devuelve null si el texto tiene algo que Code 39 no puede representar, como una ñ. */
export function encodeCode39(value: string): Bars | null {
  // El asterisco marca inicio y fin, así que no puede venir en el texto.
  if (!value || value.includes('*')) return null
  const patterns = [...`*${value.toUpperCase()}*`].map((char) => PATTERNS[char])
  if (patterns.some((pattern) => !pattern)) return null

  const bars: Bars['bars'] = []
  let x = QUIET_ZONE
  for (const pattern of patterns) {
    for (const [index, size] of [...pattern].entries()) {
      const width = size === '1' ? WIDE : 1
      if (index % 2 === 0) bars.push({ x, width })
      x += width
    }
    x += 1 // separación entre caracteres
  }
  return { width: x - 1 + QUIET_ZONE, bars }
}
