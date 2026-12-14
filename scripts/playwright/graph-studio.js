async (page) => {
  const errors = []
  page.on('pageerror', (e) => errors.push(`pageerror: ${e.message}`))
  page.on('console', (msg) => {
    if (msg.type() === 'error') errors.push(`console.error: ${msg.text()}`)
  })

  await page.waitForSelector('.gs-topbar', { timeout: 20000 })
  await page.waitForSelector('.gs-canvas', { timeout: 15000 })

  // 1. Verify initial 14-tech catalog loaded and shows C# parity
  await page.getByRole('button', { name: /Checks & Publish/ }).click()
  await page.waitForTimeout(300)
  const parityVisible = await page.getByText(/C# Technology Parity Ready: compiles cleanly to 14 Quasar technologies/).isVisible()
  if (!parityVisible) throw new Error('Expected 14-technology C# parity banner on default catalog.')

  // 2. Switch to Multi-Board Layer Cake Demo and verify 2 layers / 5 boards, 2D Layer vs 2D Board, authoring, reparent, reorder, save & reload
  const projectSelect = page.locator('select[aria-label="Active project"]')
  const demoOptionValue = await projectSelect.locator('option').evaluateAll((opts) => {
    const found = opts.find((o) => o.textContent && o.textContent.includes('Multi-Board Layer Cake'))
    return found ? found.value : null
  })
  if (!demoOptionValue) throw new Error('Expected seeded Multi-Board Layer Cake Demo project in selector.')
  await projectSelect.selectOption(demoOptionValue)
  await page.waitForTimeout(500)

  const demoPerf = await page.evaluate(() => window.__graphStudioPerf ?? null)
  if (!demoPerf || demoPerf.layerCount < 2 || demoPerf.boardCount < 5) {
    throw new Error(`Expected >=2 layers and >=5 boards in Multi-Board Demo; got: ${JSON.stringify(demoPerf)}`)
  }

  // Add a fresh sibling board on Layer 1 ("Foundations & Industry")
  const boardInput = page.getByLabel('New board name for Foundations & Industry')
  await boardInput.fill('Bio-Synthetics')
  await boardInput.press('Enter')
  await page.waitForTimeout(250)

  // Move it with touch-friendly nudge + exact origin, resize, then reparent to Layer 2 ("Propulsion & Autonomy")
  await page.getByRole('button', { name: 'Inspector', exact: true }).click()
  await page.getByRole('button', { name: 'Right →' }).click()
  await page.waitForTimeout(100)
  await page.getByLabel('Width (Nodes stay local)').fill('26')
  await page.getByLabel('Parent layer for board').selectOption('layer-operations')
  await page.waitForTimeout(200)

  // Add a node on the newly authored displaced board and connect it across boards via explicit Inspector connect
  await page.getByRole('banner').getByRole('button', { name: '+ Node', exact: true }).click()
  await page.waitForTimeout(150)
  await page.getByLabel('Target node for new edge').selectOption('mb-mag-nozzles')
  await page.getByRole('button', { name: '+ Connect Edge' }).click()
  await page.waitForTimeout(150)

  // Test 2D Layer isolation, 2D Board isolation, and 3D Stack return + Reset view
  await page.getByRole('button', { name: '2D Layer', exact: true }).first().click()
  await page.waitForTimeout(250)
  const layer2dScope = await page.evaluate(() => window.__graphStudioPerf?.isolationScope ?? null)
  if (layer2dScope !== '2d-layer') throw new Error(`Expected 2d-layer isolation scope, got ${layer2dScope}`)

  await page.getByRole('button', { name: '2D Board', exact: true }).first().click()
  await page.waitForTimeout(250)
  const board2dScope = await page.evaluate(() => window.__graphStudioPerf?.isolationScope ?? null)
  if (board2dScope !== '2d-board') throw new Error(`Expected 2d-board isolation scope, got ${board2dScope}`)

  await page.getByRole('button', { name: '3D Stack', exact: true }).click()
  await page.waitForTimeout(250)
  await page.getByRole('button', { name: 'Reset', exact: true }).click()
  await page.waitForTimeout(150)

  // Test Undo/Redo, Save, and full reload persistence of the new board & reparenting
  await page.getByRole('button', { name: 'Undo', exact: true }).click()
  await page.getByRole('button', { name: 'Redo', exact: true }).click()
  await page.getByRole('banner').getByRole('button', { name: 'Save', exact: true }).click()
  await page.waitForTimeout(700)

  await page.reload({ waitUntil: 'networkidle' })
  await page.waitForSelector('.gs-topbar', { timeout: 15000 })
  await page.locator('select[aria-label="Active project"]').selectOption(demoOptionValue)
  await page.waitForTimeout(500)
  const afterReloadPerf = await page.evaluate(() => window.__graphStudioPerf ?? null)
  if (!afterReloadPerf || afterReloadPerf.boardCount !== 6) {
    throw new Error(`Expected 6 boards to persist after reload, got: ${JSON.stringify(afterReloadPerf)}`)
  }
  const bioVisible = await page.getByText('Bio-Synthetics').first().isVisible()
  if (!bioVisible) throw new Error('Expected newly authored board "Bio-Synthetics" to persist after reload.')

  // 3. Create a Blank project, add 2 layers, define custom schema types & property, save and reload
  await page.getByRole('button', { name: '+ New' }).click()
  await page.getByPlaceholder('New project name (optional)').fill('E2E Layer Cake')
  await page.getByRole('button', { name: 'Blank (Empty Schema)' }).click()
  await page.waitForTimeout(600)

  const layerInput = page.getByPlaceholder('New elevation layer name…')
  for (const lname of ['Metallurgy', 'Propulsion']) {
    await layerInput.fill(lname)
    await page.getByRole('button', { name: '+ Layer' }).click()
    await page.waitForTimeout(120)
  }

  await page.getByRole('button', { name: 'Schema', exact: true }).click()
  await page.getByPlaceholder('New node type name…').fill('Research Topic')
  await page.getByRole('button', { name: '+ Type' }).click()
  await page.getByRole('button', { name: /Edge Types/ }).click()
  await page.getByPlaceholder('New edge type name…').fill('Depends On')
  await page.getByRole('button', { name: '+ Edge Type' }).click()
  await page.getByRole('button', { name: /Properties/ }).click()
  await page.getByPlaceholder('New property name…').fill('Cost Weight')
  await page.getByRole('button', { name: '+ Add Property Definition' }).click()

  await page.getByRole('button', { name: 'Layers', exact: true }).click()
  await page.getByRole('banner').getByRole('button', { name: '+ Node', exact: true }).click()
  await page.getByRole('banner').getByRole('button', { name: 'Save', exact: true }).click()
  await page.waitForTimeout(700)

  // 4. Measure multi-board (3 layers x 3 boards = 9 boards) 100 / 1,000 / 10,000-node scale fixtures in real browser
  const benchmarks = []
  for (const label of ['100 Nodes', '1,000 Nodes', '10,000 Nodes']) {
    await page.getByRole('button', { name: label, exact: true }).click()
    await page.waitForTimeout(700)
    const perf = await page.evaluate(() => window.__graphStudioPerf ?? null)
    if (!perf || perf.boardCount !== 9) {
      throw new Error(`Expected 9 boards in multi-board benchmark '${label}', got: ${JSON.stringify(perf)}`)
    }
    benchmarks.push({ fixture: label, perf })
  }

  // 5. Responsive mobile iPhone portrait check (390 x 844)
  await page.setViewportSize({ width: 390, height: 844 })
  await page.waitForTimeout(300)
  const overflowX = await page.evaluate(() => document.documentElement.scrollWidth - window.innerWidth)
  if (overflowX > 2) throw new Error(`Mobile 390px horizontal overflow detected: ${overflowX}px`)
  const mobileNavVisible = await page.locator('.gs-mobile-nav').isVisible()
  if (!mobileNavVisible) throw new Error('Expected mobile bottom navigation bar at 390px width.')

  // Open mobile Layers sheet and confirm zero horizontal overflow with nested Layer -> Board cards
  await page.locator('.gs-mobile-nav').getByRole('button', { name: 'Layers' }).click()
  await page.waitForTimeout(200)
  const sheetOverflowX = await page.evaluate(() => document.documentElement.scrollWidth - window.innerWidth)
  if (sheetOverflowX > 2) throw new Error(`Mobile Layers sheet horizontal overflow detected: ${sheetOverflowX}px`)

  // Verify PWA manifest link present
  const manifestHref = await page.locator('link[rel="manifest"]').getAttribute('href')
  if (manifestHref !== '/graph-studio-manifest.webmanifest') {
    throw new Error(`Unexpected manifest href: ${manifestHref}`)
  }

  if (errors.length > 0) {
    throw new Error(`Browser console/page errors:\n${errors.join('\n')}`)
  }

  return JSON.stringify({ status: 'GRAPH_STUDIO_BROWSER_OK', benchmarks })
}
