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

  // 2. Create a Blank project, define custom schema types & property, add 3 layers, nodes, edge, and save/reload
  await page.getByRole('button', { name: '+ New' }).click()
  await page.getByPlaceholder('New project name (optional)').fill('E2E Layer Cake')
  await page.getByRole('button', { name: 'Blank (Empty Schema)' }).click()
  await page.waitForTimeout(600)

  // Add 3 topic layers
  const layerInput = page.getByPlaceholder('New topic layer name…')
  for (const lname of ['Metallurgy', 'Propulsion', 'Guidance']) {
    await layerInput.fill(lname)
    await page.getByRole('button', { name: '+ Layer' }).click()
    await page.waitForTimeout(120)
  }

  // Define a custom node type, edge type, and metadata property in Schema Designer
  await page.getByRole('button', { name: 'Schema', exact: true }).click()
  await page.getByPlaceholder('New node type name…').fill('Research Topic')
  await page.getByRole('button', { name: '+ Type' }).click()
  await page.getByRole('button', { name: /Edge Types/ }).click()
  await page.getByPlaceholder('New edge type name…').fill('Depends On')
  await page.getByRole('button', { name: '+ Edge Type' }).click()
  await page.getByRole('button', { name: /Properties/ }).click()
  await page.getByPlaceholder('New property name…').fill('Cost Weight')
  await page.getByRole('button', { name: '+ Add Property Definition' }).click()

  // Switch back to Layers, add 2 nodes, isolate 2D and switch back to 3D, undo/redo, save, and reload
  await page.getByRole('button', { name: 'Layers', exact: true }).click()
  await page.getByRole('button', { name: '+ Node', exact: true }).click()
  await page.getByRole('button', { name: '+ Node', exact: true }).click()
  await page.getByRole('button', { name: '2D Layer' }).click()
  await page.waitForTimeout(250)
  await page.getByRole('button', { name: '3D Stack' }).click()
  await page.waitForTimeout(250)

  await page.getByRole('button', { name: 'Undo' }).click()
  await page.getByRole('button', { name: 'Redo' }).click()
  await page.getByRole('banner').getByRole('button', { name: 'Save', exact: true }).click()
  await page.waitForTimeout(700)

  // Reload and confirm project persisted in SQLite
  await page.reload({ waitUntil: 'networkidle' })
  await page.waitForSelector('.gs-topbar', { timeout: 15000 })
  const projectOptions = await page.locator('select[aria-label="Active project"] option').allTextContents()
  if (!projectOptions.some((t) => t.includes('E2E Layer Cake'))) {
    throw new Error(`Expected "E2E Layer Cake" to persist after reload. Found: ${projectOptions.join(', ')}`)
  }

  // 3. Measure 100 / 1,000 / 10,000-node scale fixtures in real browser
  const benchmarks = []
  for (const label of ['100 Nodes', '1,000 Nodes', '10,000 Nodes']) {
    await page.getByRole('button', { name: label, exact: true }).click()
    await page.waitForTimeout(600)
    const perf = await page.evaluate(() => window.__graphStudioPerf ?? null)
    benchmarks.push({ fixture: label, perf })
  }

  // 4. Responsive mobile iPhone portrait check (390 x 844)
  await page.setViewportSize({ width: 390, height: 844 })
  await page.waitForTimeout(300)
  const overflowX = await page.evaluate(() => document.documentElement.scrollWidth - window.innerWidth)
  if (overflowX > 2) throw new Error(`Mobile 390px horizontal overflow detected: ${overflowX}px`)
  const mobileNavVisible = await page.locator('.gs-mobile-nav').isVisible()
  if (!mobileNavVisible) throw new Error('Expected mobile bottom navigation bar at 390px width.')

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
