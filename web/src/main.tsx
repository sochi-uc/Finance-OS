import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import '@fontsource-variable/bricolage-grotesque/wght.css'
import './styles/tokens.css'
import './styles/base.css'
import './styles/parts.css'
import './styles/shell.css'
import './styles/wallet.css'
import './styles/pages.css'
import './styles/forms-settings.css'
import './styles/motion.css'
import './styles/notices.css'
import './styles/touch.css'
import App from './App'

// Safari on iPhone only shows :active on a page that listens for touches.
document.addEventListener('touchstart', () => {}, { passive: true })

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <App />
  </StrictMode>,
)
