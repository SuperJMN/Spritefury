import test from 'node:test'
import assert from 'node:assert/strict'
import {inicio, avanzar, duracion} from '../src/common/escena.js'

const lucha = (id, hp) => [id, id, 50, hp, 100, '']
function reproducir(antes, pantalla) {
  const luchadores = inicio(antes, pantalla), memoria = {}
  for (const suceso of pantalla.e)
    for (let t = 1; t <= duracion(suceso); t++) avanzar(suceso, t, luchadores, memoria, ['fire'])
  return luchadores
}

test('un turno termina con la vida y la posición finales', () => {
  const antes = inicio(null, {p: lucha('a', 100), f: lucha('b', 90), e: []})
  const [yo, rival] = reproducir(antes, {p: lucha('a', 60), f: lucha('b', 0),
    e: [['t', 'Ascuas'], ['a', 1, 'fire', 'special', ''], ['h', 0, 60], ['a', 0, 'fire', 'special', ''], ['h', 1, 0], ['k', 1]]})
  assert.deepEqual([yo.hp, yo.dx, yo.dy, yo.o], [60, 0, 0, 1])
  assert.deepEqual([rival.hp, rival.o], [0, 0])
})

test('el relevo entra con sus datos en su lado', () => {
  const antes = inicio(null, {p: lucha('a', 0), f: lucha('b', 90), e: []})
  const [yo, rival] = reproducir(antes, {p: lucha('c', 70), f: lucha('b', 90), e: [['s', 0, lucha('c', 70)]]})
  assert.deepEqual([yo.id, yo.hp, yo.dx, yo.o], ['c', 70, 0, 1])
  assert.equal(rival.id, 'b')
})
