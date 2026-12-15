import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import '../index.css'
import './torch.css'
import TorchDesigner from './TorchDesigner'
import { installMobileZoomGuard } from '../shell/installMobileZoomGuard.ts'

installMobileZoomGuard()

createRoot(document.getElementById('root')!).render(
  <StrictMode><TorchDesigner /></StrictMode>,
)
