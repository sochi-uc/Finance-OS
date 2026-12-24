import { useRef } from 'react'
import { api } from '../../api/client'
import { useApp } from '../../state/actions'
import { Card } from '../../ui/Bits'
import Icon from '../../ui/Icon'

export default function DataTools() {
  const { data, run, toast, open } = useApp()
  const file = useRef<HTMLInputElement>(null)
  const empty = data.holdings.length === 0 && data.budget.length === 0 && data.watchlist.length === 0 && data.valuation.netWorth === 0

  const exportJson = () => {
    const url = URL.createObjectURL(new Blob([JSON.stringify(data, null, 2)], { type: 'application/json' }))
    Object.assign(document.createElement('a'), { href: url, download: `finance-os-${new Date().toISOString().slice(0, 10)}.json` }).click()
    URL.revokeObjectURL(url)
  }

  return (
    <Card title="Data">
      <div className="setting">
        <div>
          <div className="strong">Export</div>
          <div className="muted small">Download everything as JSON.</div>
        </div>
        <button type="button" className="btn" onClick={exportJson}>
          <Icon name="download" size={15} /> Export
        </button>
      </div>
      <div className="setting">
        <div>
          <div className="strong">Import from Finance OS v1</div>
          <div className="muted small">Open the old app’s <code>/api/state</code>, save it as a file, and pick it here. Only into an empty portfolio.</div>
        </div>
        <button type="button" className="btn" disabled={!empty} onClick={() => file.current?.click()}>
          <Icon name="upload" size={15} /> Import
        </button>
        <input
          ref={file}
          type="file"
          accept="application/json,.json"
          hidden
          onChange={async (e) => {
            const f = e.target.files?.[0]
            e.target.value = ''
            if (!f) return
            if (f.size > 2 * 1024 * 1024) return toast('File is larger than 2 MB', 'error')
            let state: unknown
            try {
              state = JSON.parse(await f.text())
            } catch {
              return toast('That file is not valid JSON', 'error')
            }
            if (await run(() => api.importLegacy(state))) toast('Imported your v1 data')
          }}
        />
      </div>
      <div className="setting">
        <div>
          <div className="strong">Sample portfolio</div>
          <div className="muted small">Fill an empty account with example data to explore.</div>
        </div>
        <button
          type="button"
          className="btn"
          disabled={!empty}
          onClick={() =>
            open({
              kind: 'confirm',
              title: 'Load sample data?',
              body: 'Adds example balances, positions, a budget and research cards.',
              confirm: 'Load sample',
              onConfirm: async () => {
                const ok = await run(() => api.loadSample())
                if (ok) toast('Sample loaded')
                return ok
              },
            })
          }
        >
          Load
        </button>
      </div>
    </Card>
  )
}
