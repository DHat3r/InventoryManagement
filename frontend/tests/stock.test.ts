import assert from 'node:assert/strict'
import { test } from 'node:test'
import { stockLevel } from '../src/utils/stock.ts'

test('bajo el mínimo dice cuánto falta y qué parte está cubierta', () => {
  assert.deepEqual(stockLevel({ stockQuantity: 6, minStockLevel: 20 }), { missing: 14, percent: 30 })
  assert.deepEqual(stockLevel({ stockQuantity: 0, minStockLevel: 20 }), { missing: 20, percent: 0 })
})

test('en el mínimo o sobre él no falta nada', () => {
  assert.deepEqual(stockLevel({ stockQuantity: 20, minStockLevel: 20 }), { missing: 0, percent: 100 })
  assert.deepEqual(stockLevel({ stockQuantity: 48, minStockLevel: 15 }), { missing: 0, percent: 100 })
  assert.deepEqual(stockLevel({ stockQuantity: 0, minStockLevel: 0 }), { missing: 0, percent: 100 })
})
