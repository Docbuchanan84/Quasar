import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import '../index.css'
import GalaxyLabApp from './GalaxyLabApp'
import { installMobileZoomGuard } from '../shell/installMobileZoomGuard.ts'

installMobileZoomGuard()

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <GalaxyLabApp />
  </StrictMode>,
)
