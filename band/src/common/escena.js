// Convierte los sucesos de un turno en fotogramas. Cada suceso dura unos pasos y al terminar deja su estado final.
export const PASO = 50
export const SUELO = [{x: 58, y: 284}, {x: 142, y: 206}]
const CAEN = ['electric', 'rock', 'ground', 'ice']
const FX = 72

export function vidaColor(hp, max) {
  const q = hp / max
  return q > .5 ? '#48e07a' : q > .2 ? '#ffc83d' : '#ff5a4d'
}

export function luchador(d) {
  return {id: d[0], nombre: d[1], nivel: d[2], hp: d[3], max: d[4], estado: d[5], dx: 0, dy: 0, o: 1}
}

// Combatientes tal y como estaban antes de los sucesos: se deduce del estado final si la pantalla es nueva.
export function inicio(anteriores, pantalla) {
  const final = [luchador(pantalla.p), luchador(pantalla.f)]
  return final.map((x, lado) => {
    const antes = anteriores && anteriores[lado]
    const entra = pantalla.e.some(e => e[0] === 's' && e[1] === lado)
    if (antes && (antes.id === x.id || entra)) return {...antes, dx: 0, dy: 0, o: antes.hp > 0 ? 1 : 0}
    return {...x}
  })
}

export function efecto(suceso, efectos) {
  const estado = suceso[3] === 'status'
  if (estado) return 'estado'
  if (suceso[3] === 'physical' && ['normal', 'dark', 'dragon', 'bug', ''].indexOf(suceso[2]) >= 0) return 'golpe'
  return efectos.indexOf(suceso[2]) >= 0 ? suceso[2] : 'golpe'
}

export function duracion(suceso, rapido) {
  switch (suceso[0]) {
    case 't': return rapido ? 4 : Math.min(34, 14 + Math.floor(suceso[1].length / 3))
    case 'a': return 14
    case 'h': return 11
    case 'k': return 10
    default: return 9
  }
}

// Modifica los luchadores para el paso t (de 1 a duracion) y devuelve el texto o el efecto que haya que dibujar.
export function avanzar(suceso, t, luchadores, memoria, efectos) {
  const lado = suceso[1], total = duracion(suceso), fin = t >= total
  if (suceso[0] === 't') return {texto: suceso[1]}
  const x = luchadores[lado]
  if (suceso[0] === 'a') {
    const sentido = lado === 0 ? 1 : -1, e = t <= 3 ? t : t <= 6 ? 6 - t : 0
    x.dx = e ? e * 6 * sentido : 0
    x.dy = e ? -e * 4 * sentido : 0
    const nombre = efecto(suceso, efectos)
    if (t < 4 || fin) return {}
    const q = Math.min(1, (t - 3) / 8)
    const de = SUELO[lado], a = SUELO[1 - lado]
    const cx = de.x - FX / 2, cy = de.y - 90, ax = a.x - FX / 2, ay = a.y - 90
    if (nombre === 'estado') return {fx: {nombre, x: cx, y: cy - q * 26}}
    if (nombre === 'golpe') return {fx: {nombre, x: ax + (t % 2 ? 6 : -6), y: ay + (t - 8) * 3}}
    if (CAEN.indexOf(nombre) >= 0) return {fx: {nombre, x: ax, y: ay - (1 - q) * 110}}
    return {fx: {nombre, x: cx + (ax - cx) * q, y: cy + (ay - cy) * q}}
  }
  if (suceso[0] === 'h') {
    if (t === 1) memoria.hp = x.hp
    const baja = suceso[2] < memoria.hp
    x.hp = fin ? suceso[2] : Math.round(memoria.hp + (suceso[2] - memoria.hp) * t / total)
    x.dx = fin || !baja ? 0 : t % 2 ? 4 : -4
    x.o = fin || !baja || t % 2 ? 1 : .3
    return {}
  }
  if (suceso[0] === 'k') {
    x.dy = t * 6
    x.o = fin ? 0 : 1 - t / total
    return {}
  }
  if (suceso[0] === 's') {
    if (t === 1) Object.assign(x, luchador(suceso[2]))
    x.o = fin ? 1 : t / total
    x.dx = fin ? 0 : (total - t) * (lado === 0 ? -9 : 9)
  }
  return {}
}
