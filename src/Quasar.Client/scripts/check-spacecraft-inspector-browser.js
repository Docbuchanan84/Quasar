// Playwright CLI run-code --filename. Use a fresh disposable Solar System host.
// oxlint-disable-next-line no-unused-expressions -- CLI evaluates this function.
async (page) => {
  const check = (condition, message) => {
    if (!condition) throw new Error(message)
  }
  const address = new URL(page.url())
  check(address.hostname === '127.0.0.1' && address.port !== '5080', 'Use an isolated loopback host')

  const inspector = page.locator('.spacecraft-inspector')
  const mission = inspector.locator('.spacecraft-mission')
  const status = inspector.locator('.spacecraft-status')
  const timeline = inspector.locator('.spacecraft-timeline')
  const mass = inspector.locator('.spacecraft-mass-labels')
  const button = (name) => page.getByRole('button', { name, exact: true })
  const order = (name) => inspector.getByRole('button', { name, exact: true })
  const disclosure = (name) => inspector.locator('summary').filter({ hasText: name })
  const cancel = inspector.getByRole('button', { name: /^Cancel (?:committed )?course$/i })
  const visible = (locator) => locator.waitFor({ state: 'visible' })
  const name = (shipName) => inspector.locator('.spacecraft-name').filter({ hasText: shipName })
  const snapshot = () => page.evaluate(async () => (await fetch('/api/lab')).json())
  const errors = []
  page.on('pageerror', (error) => errors.push(error.message))

  const command = async (control, operation, shipId) => {
    const completed = page.waitForResponse((response) => {
      const request = response.request()
      return new URL(response.url()).pathname === '/api/lab/commands' &&
        request.method() === 'POST' && request.postDataJSON()?.operation === operation
    })
    await control.click()
    const response = await completed
    const fields = response.request().postDataJSON()
    check(fields.shipId === shipId, `Unexpected ship for ${operation}: ${fields.shipId}`)
    check(response.ok(), `${operation} returned ${response.status()}`)
    return { fields, state: await response.json() }
  }

  const checkWidth = async (width) => {
    await page.setViewportSize({ width, height: 874 })
    const fit = await inspector.evaluate((panel) =>
      panel.scrollWidth <= panel.clientWidth && document.documentElement.scrollWidth <= window.innerWidth)
    check(fit, `Inspector or page overflows at ${width}px`)
  }

  const capture = async (ship) => {
    await page.setViewportSize({ width: 1440, height: 900 })
    await inspector.screenshot({ path: `output/playwright/inspector-${ship}-desktop.png` })
    await checkWidth(320)
    await checkWidth(430)
    await checkWidth(402)
    check(await order('Plot Course').evaluate((element) => element.getBoundingClientRect().height >= 44),
      'Plot Course should retain a 44px touch target')
    await inspector.screenshot({ path: `output/playwright/inspector-${ship}-phone.png` })
    await page.setViewportSize({ width: 1440, height: 900 })
  }

  await page.setViewportSize({ width: 1440, height: 900 })
  await visible(page.getByText('No saved campaigns found.', { exact: true }))
  await button('New Game').click()
  await page.getByLabel('Campaign name').fill('Spacecraft Inspector smoke')
  await button('Create Campaign').click()
  await visible(name('Pathfinder'))
  await visible(mission.getByText('No committed course', { exact: true }))
  check(await cancel.count() === 0, 'Pathfinder has no cancel action before committing')
  await disclosure('Navigation & coordinates').click()
  for (const axis of ['x', 'y', 'z']) await visible(inspector.getByTestId(`position-${axis}`))
  await disclosure('Navigation & coordinates').click()

  await disclosure('Manual engine burn').click()
  const ignition = await command(order('Ignite engine'), 'start-burn', 'ship-pathfinder')
  check(ignition.fields.burnDirection === 'prograde' && ignition.fields.burnSeconds === 30,
    'The existing manual engine burn payload is intact')
  await visible(order('Cut thrust'))
  check(await order('Plot Course').isDisabled(), 'Plot Course must be unavailable during a manual burn')
  await command(order('Cut thrust'), 'cut-thrust', 'ship-pathfinder')
  const manualBurn = disclosure('Manual engine burn')
  if (await manualBurn.evaluate((summary) => summary.parentElement.open)) await manualBurn.click()

  const beforePreview = await snapshot()
  await order('Plot Course').click()
  const courseEditor = page.getByRole('region', { name: 'Course plotting' })
  await courseEditor.getByLabel('Course destination').selectOption('planet-earth')
  await visible(courseEditor.getByRole('button', { name: /^Fastest/ }))
  const afterPreview = await snapshot()
  check(afterPreview.revision === beforePreview.revision && !afterPreview.world.trajectory,
    'Reviewing a plotted course changed the campaign')
  const commit = await command(courseEditor.getByRole('button', { name: 'Issue Order' }), 'commit-course', 'ship-pathfinder')
  check(commit.fields.previewId && commit.state.world.ship.destinationId === 'planet-earth',
    'Course confirmation should order the reviewed destination by preview token')
  await visible(mission.getByText('Earth', { exact: true }))
  await visible(cancel)
  await visible(timeline)
  await capture('pathfinder')

  await button('Launch Surveyor').click()
  await visible(name('Surveyor'))
  check(/Dry mass.*70\s*%/.test(await mass.innerText()), 'Surveyor dry mass is 70% of wet mass')
  check(/Argon.*30\s*%/.test(await mass.innerText()), 'Surveyor argon is 30% of wet mass')
  check(await timeline.count() === 0 && await cancel.count() === 0,
    'Surveyor must not inherit Pathfinder’s mission or flight timeline')
  await capture('surveyor')

  await button('Launch Sundiver sail trial').click()
  await visible(name('Sundiver'))
  await visible(status.filter({ hasText: /sail feathered/i }))
  await visible(inspector.getByText('Gravity primary', { exact: true }))
  await visible(inspector.locator('.spacecraft-telemetry').getByText('Distance from Sun', { exact: true }))
  check(await mass.count() === 0 && await disclosure('Manual engine burn').count() === 0,
    'Sundiver must not have rocket mass or burn controls')
  await capture('sundiver')

  await disclosure('Manual sail controls').click()
  const beforeTrim = await snapshot()
  await order('Compare trim with coast').click()
  await visible(order('Confirm sail trim'))
  check((await snapshot()).revision === beforeTrim.revision, 'A sail preview changed the campaign')
  const trim = await command(order('Confirm sail trim'), 'start-sail-trim', 'ship-sundiver')
  check(trim.fields.previewId && trim.state.world.solarSail.angleDegrees === 35,
    'Sail trim confirmation should use the existing preview token and draft angle')
  await command(order('Feather sail now'), 'feather-sail', 'ship-sundiver')
  await visible(status.filter({ hasText: /sail feathered/i }))

  check(errors.length === 0, errors.join(', '))
  return 'SPACECRAFT_INSPECTOR_BROWSER_OK'
}
