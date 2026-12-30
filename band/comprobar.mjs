// Arranca la página ya compilada, sin el reloj: carga sus módulos, evalúa toda la plantilla y pide la primera pantalla.
import {readFileSync, writeFileSync, mkdtempSync, existsSync} from 'node:fs'
import {join} from 'node:path'
import {tmpdir} from 'node:os'
import {pathToFileURL} from 'node:url'
import assert from 'node:assert/strict'

const carpeta = process.argv[2]
const copia = join(mkdtempSync(join(tmpdir(), 'banda-')), 'index.mjs')
writeFileSync(copia, readFileSync(join(carpeta, 'pages/index/index.js')))
const enviados = [], enlace = {send: x => enviados.push(x.data)}
const modulos = {'@app-module/system.interconnect': {instance: () => enlace}, '@app-module/system.app': {}, '@app-module/system.router': {}}
const relojes = new Set()
const global = {
  setTimeout: (f, ms) => { const t = setTimeout(f, ms); relojes.add(t); return t },
  setInterval: (f, ms) => { const t = setInterval(f, ms); relojes.add(t); return t },
  clearTimeout, clearInterval, $app_require$: x => modulos[x], $translateStyle$: x => x
}
globalThis.$app_require$ = global.$app_require$
globalThis.$translateStyle$ = x => x
globalThis.aiot = {
  __ce__: (tipo, o, hijos) => ({tipo, o: o.__opts__, hijos: hijos || []}),
  __ci__: (o, f) => ({si: o.__opts__.shown, f}),
  __cf__: (o, f) => ({lista: o.__opts__.exp, f})
}
let definicion
globalThis.$app_define$ = () => {}
const pagina = (await import(pathToFileURL(copia))).default
const app = {}
const salida = pagina(global, globalThis, {}, app, {}) || app
definicion = {}
const entrada = salida.entry || app.entry || global.entry
assert.equal(typeof entrada, 'function', 'la página compilada no expone su entrada')
entrada(definicion)
const def = definicion.default
const vm = Object.assign({$app: {exit() {}}}, def.private)
for (const k in def) if (typeof def[k] === 'function' && k !== 'template') vm[k] = def[k].bind(vm)
const valor = x => typeof x === 'function' ? x() : x
function pintar(n) {
  if (Array.isArray(n)) return n.flatMap(pintar)
  if (n.si) return n.si() ? pintar(n.f()) : []
  if (n.lista) return n.lista().flatMap((x, i) => pintar(n.f(i, x)))
  const o = n.o, src = valor(o.src || (o.attrs && o.attrs.src))
  if (src) assert.ok(existsSync(join(carpeta, src)), `falta ${src}`)
  valor(o.style)
  return [valor(o.value), ...n.hijos.flatMap(pintar)].filter(x => typeof x === 'string')
}
const textos = () => pintar(def.template(vm))
assert.ok(textos().includes('Spritefury'))
def.onReady.call(vm)
assert.equal(enviados.length, 1)
const responder = async p => {
  enlace.onmessage({data: {id: enviados.at(-1).id, n: 0, k: 1, d: JSON.stringify(p)}})
  await new Promise(r => setTimeout(r, 60))
}
await responder({v: 'm', r: 1, t: 'Menú', s: '', b: 0, l: [['Jugar', 'Ya', '', 1]]})
assert.ok(textos().includes('Jugar'))
vm.elegir(0)
await responder({v: 'b', r: 2, p: ['a', 'Ana', 50, 9, 9, ''], f: ['b', 'Blas', 50, 9, 9, ''], e: [], t: '¿Qué hará Ana?', g: '', b: 1,
  l: [['Golpe', '#4D5468', '5/5', 1], ['Más', '', '', 1]]})
assert.ok(textos().includes('Golpe') && textos().includes('Ana'))
relojes.forEach(clearTimeout)
console.log('La página compilada arranca, pinta el menú y pinta un combate')
