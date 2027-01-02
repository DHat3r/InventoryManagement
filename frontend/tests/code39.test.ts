import assert from 'node:assert/strict'
import { test } from 'node:test'
import { encodeCode39 } from '../src/components/code39.ts'

test('codifica un SKU con las barras de la norma', () => {
  const result = encodeCode39('A')
  // 3 caracteres (*A*) de 5 barras; cada uno mide 15 módulos, con 2 separaciones y dos márgenes de 10
  assert.equal(result?.bars.length, 15)
  assert.equal(result?.width, 3 * 15 + 2 + 20)
  // A es ancha, angosta, angosta, angosta, ancha
  assert.deepEqual(result?.bars.slice(5, 10).map((bar) => bar.width), [3, 1, 1, 1, 3])
})

test('cada carácter tiene exactamente 3 franjas anchas y es distinto de los demás', () => {
  const chars = '0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ-. '
  const shapes = [...chars].map((char) => {
    const result = encodeCode39(char)
    assert.equal(result?.width, 67, char)
    return JSON.stringify(result?.bars)
  })
  assert.equal(new Set(shapes).size, chars.length)
})

test('no inventa un código para lo que no se puede representar', () => {
  for (const value of ['', 'ÑA-1', 'A*B']) assert.equal(encodeCode39(value), null)
})
