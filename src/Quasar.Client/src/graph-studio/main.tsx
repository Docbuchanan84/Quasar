import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import './graphStudio.css'
import GraphStudioApp from './GraphStudioApp.tsx'

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <GraphStudioApp />
  </StrictMode>,
)
