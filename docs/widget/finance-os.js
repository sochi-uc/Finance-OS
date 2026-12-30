// Finance OS widget for the Scriptable app (iPhone).
//
// Setup: paste this into a new script in Scriptable, run it once, and give it your app's address and a
// READ-ONLY key (Finance OS > Settings > Security). Then add a Scriptable widget and pick this script.
// The address and key stay in the iPhone's Keychain. Set the widget's Parameter to "hide" to mask amounts.

const URL_KEY = 'financeos.url'
const TOKEN_KEY = 'financeos.key'
const HIDE = String(args.widgetParameter || '').trim().toLowerCase() === 'hide'

const INK = Color.dynamic(new Color('#14181a'), new Color('#f1f3f3'))
const MUTED = Color.dynamic(new Color('#5e676c'), new Color('#8f979b'))
const PAPER = Color.dynamic(new Color('#ffffff'), new Color('#17191a'))
const GAIN = Color.dynamic(new Color('#0b7a4b'), new Color('#41cf90'))
const LOSS = Color.dynamic(new Color('#c8253a'), new Color('#ff7482'))
const WARN = Color.dynamic(new Color('#955200'), new Color('#f3b04d'))

async function setup() {
  const a = new Alert()
  a.title = 'Connect Finance OS'
  a.message = 'Your app address, and a read-only key from Settings > Security.'
  a.addTextField('https://your-server:8443', Keychain.contains(URL_KEY) ? Keychain.get(URL_KEY) : '')
  a.addSecureTextField('fos_…', '')
  a.addAction('Save')
  a.addCancelAction('Cancel')
  if ((await a.present()) < 0) return
  const url = a.textFieldValue(0).trim().replace(/\/+$/, '')
  const key = a.textFieldValue(1).trim()
  if (!url.startsWith('https://')) throw new Error('The address must start with https://')
  Keychain.set(URL_KEY, url)
  if (key) Keychain.set(TOKEN_KEY, key)
}

async function get(path) {
  const r = new Request(Keychain.get(URL_KEY) + '/api' + path)
  r.headers = { Authorization: 'Bearer ' + Keychain.get(TOKEN_KEY) }
  r.timeoutInterval = 15
  const body = await r.loadJSON()
  if (r.response.statusCode !== 200) throw new Error('Finance OS said ' + r.response.statusCode)
  return body
}

// The last good answer is kept, so a phone with no signal still shows something, dated.
async function load() {
  const fm = FileManager.local()
  const file = fm.joinPath(fm.documentsDirectory(), 'finance-os-widget.json')
  try {
    const [p, n, d] = await Promise.all([get('/portfolio'), get('/notices'), get('/dividends')])
    const history = p.netWorthHistory || []
    const before = history.length > 1 ? history[history.length - 2].netWorth : null
    const data = {
      at: Date.now(),
      netWorth: p.valuation.netWorth,
      change: before === null ? null : p.valuation.netWorth - before,
      investments: p.valuation.investmentsNgn,
      dividends: d.thisYear,
      notices: n.groups
        .filter((g) => g.key !== 'ideas')
        .flatMap((g) => g.items)
        .sort((a, b) => a.priority - b.priority)
        .slice(0, 3)
        .map((i) => ({ title: i.title, tone: i.tone })),
    }
    fm.writeString(file, JSON.stringify(data))
    return data
  } catch (e) {
    if (fm.fileExists(file)) return { ...JSON.parse(fm.readString(file)), stale: true }
    throw e
  }
}

function money(n) {
  if (HIDE) return '₦••••'
  return (n < 0 ? '−₦' : '₦') + Math.round(Math.abs(n)).toLocaleString('en-NG')
}
const masked = (s) => (HIDE ? s.replace(/₦[\d,]+(\.\d+)?/g, '₦••••') : s)

function text(stack, value, size, color, weight) {
  const t = stack.addText(value)
  t.font = weight ? Font.boldSystemFont(size) : Font.systemFont(size)
  t.textColor = color
  t.lineLimit = 1
  t.minimumScaleFactor = 0.6
  return t
}

function build(data, family) {
  const w = new ListWidget()
  w.url = Keychain.get(URL_KEY)
  w.refreshAfterDate = new Date(Date.now() + 20 * 60 * 1000) // iOS decides when it really refreshes

  if (family && family.startsWith('accessory')) {
    text(w, 'Net worth', 11, MUTED)
    text(w, money(data.netWorth), 18, INK, true)
    if (data.notices[0]) text(w, masked(data.notices[0].title), 11, MUTED)
    return w
  }

  w.backgroundColor = PAPER
  w.setPadding(14, 16, 14, 16)
  text(w, 'Net worth', 12, MUTED)
  text(w, money(data.netWorth), family === 'small' ? 24 : 32, INK, true)
  if (data.change !== null) text(w, (data.change >= 0 ? '+' : '') + money(data.change) + ' since last month', 12, data.change >= 0 ? GAIN : LOSS)
  w.addSpacer()

  if (family !== 'small') {
    const row = w.addStack()
    for (const [label, value] of [['Investments', data.investments], ['Dividends this year', data.dividends]]) {
      const col = row.addStack()
      col.layoutVertically()
      text(col, label, 11, MUTED)
      text(col, money(value), 16, INK, true)
      row.addSpacer()
    }
    w.addSpacer(8)
  }

  for (const n of data.notices.slice(0, family === 'large' ? 3 : 1)) {
    text(w, masked(n.title), 12, n.tone === 'warn' ? WARN : n.tone === 'good' ? GAIN : INK)
  }
  if (data.stale) text(w, 'Last reached ' + new Date(data.at).toLocaleString(), 10, MUTED)
  return w
}

async function main() {
  if (!config.runsInWidget && !config.runsInAccessoryWidget) await setup()
  if (!Keychain.contains(URL_KEY) || !Keychain.contains(TOKEN_KEY)) {
    const w = new ListWidget()
    w.addText('Open this script in Scriptable to connect Finance OS.')
    return w
  }
  try {
    return build(await load(), config.widgetFamily || 'medium')
  } catch (e) {
    const w = new ListWidget()
    w.addText('Finance OS can’t be reached. ' + e.message)
    return w
  }
}

const widget = await main()
if (config.runsInWidget || config.runsInAccessoryWidget) Script.setWidget(widget)
else await widget.presentMedium()
Script.complete()
