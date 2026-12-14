import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import './graphStudio.css'
import GraphStudioApp from './GraphStudioApp.tsx'
import { installMobileZoomGuard } from '../shell/installMobileZoomGuard.ts'

installMobileZoomGuard()

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <GraphStudioApp />
  </StrictMode>,
)
