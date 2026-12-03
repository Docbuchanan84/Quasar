// Playwright CLI run-code --filename. Use a fresh disposable Solar System host.
// oxlint-disable-next-line no-unused-expressions -- CLI evaluates this function.
async (page) => {
  const check = (condition, message) => { if (!condition) throw new Error(message) }
  const address = new URL(page.url())
  check(address.hostname === '127.0.0.1' && address.port !== '5080', 'Use an isolated loopback host')
  const button = (name) => page.getByRole('button', { name, exact: true })
  const label = (name) => page.getByLabel(name, { exact: true })
  const visible = (locator) => locator.waitFor({ state: 'visible' })
  const workspacePath = '/api/lab/planets/planet-earth'
  const snapshot = (path = workspacePath) => page.evaluate(async (url) => (await fetch(url)).json(), path)
  const errors = []
  page.on('pageerror', (error) => errors.push(error.message))

  const hadCampaign = !!(await snapshot('/api/campaigns/status')).campaign
  await button('New Game').click()
  await label('Campaign name').fill('Planetary maps smoke')
  await button('Create Campaign').click()
  if (hadCampaign) await button('Start New Game').click()
  await button('Earth').click()
  const openWorkspace = page.getByRole('link', { name: 'Open planetary workspace' })
  await visible(openWorkspace)
  await visible(page.getByText('Equatorial gravity', { exact: true }))
  const system = await snapshot('/api/lab')
  await openWorkspace.click()
  await visible(page.getByRole('heading', { name: 'Earth', exact: true }))
  check((await snapshot()).instanceId === system.instanceId, 'Workspace changed campaigns')
  let systemPolls = 0
  const countSystemPolls = (request) => {
    if (request.method() === 'GET' && new URL(request.url()).pathname === '/api/lab') systemPolls++
  }
  page.on('request', countSystemPolls)

  const map = (view) => page.locator(`canvas[aria-label="${view === '2D' ? '2D planetary reference map' : '3D planetary reference globe'}"]`)
  const tap = async (view, point) => {
    const canvas = map(view)
    await visible(canvas)
    const bounds = await canvas.boundingBox()
    const position = point(bounds.width, bounds.height)
    if (await page.evaluate(() => navigator.maxTouchPoints > 0)) await canvas.tap({ position })
    else await canvas.click({ position })
  }
  const center = (width, height) => ({ x: width / 2, y: height / 2 })
  const coordinateText = () => page.getByTestId('fixture-coordinates').innerText()
  const setCoordinate = async (latitude, longitude) => {
    await label('Latitude (°)').fill(String(latitude))
    await label('Longitude (°)').fill(String(longitude))
  }

  await button('Place fixture').click()
  await tap('2D', center)
  await button('Confirm placement').click()
  await visible(button('Installation 1'))
  const coordinates1 = await coordinateText()
  const first = (await snapshot()).entities[0]
  check(Math.abs(first.latitudeDegrees) < 1 && Math.abs(first.longitudeDegrees) < 1, '2D center did not pick the prime meridian')
  await tap('2D', (width, height) => ({ x: width / 2 + 65, y: height / 2 }))
  check(await page.getByTestId('fixture-coordinates').count() === 0, 'Blank 2D point did not release the selection')
  await button('3D').click()
  await tap('3D', center)
  check(await coordinateText() === coordinates1, '3D marker did not select the canonical 2D placement')

  await button('Place fixture').click()
  await tap('3D', (width, height) => ({ x: width / 2 + 26, y: height / 2 - 23 }))
  await button('Confirm placement').click()
  await visible(button('Installation 2'))
  const coordinates2 = await coordinateText()
  const second = (await snapshot()).entities.find((entity) => entity.id !== first.id)
  check(Math.abs(second.latitudeDegrees) > 2 && Math.abs(second.longitudeDegrees) > 2, '3D ray did not pick an off-axis position')
  await button('2D').click()
  check(await coordinateText() === coordinates2, 'Switching maps lost the selected fixture')
  await tap('2D', (width, height) => ({ x: width / 2 - 65, y: height / 2 }))
  await tap('2D', (width, height) => {
    const size = Math.min(width - 28, (height - 60) * 2)
    return { x: width / 2 + size * second.longitudeDegrees / 360, y: height / 2 - size * second.latitudeDegrees / 360 }
  })
  check(await coordinateText() === coordinates2, '2D marker did not select the canonical 3D placement')
  await button('Reposition').click()
  await setCoordinate(90, 125)
  await button('Confirm reposition').click()
  await button('Reposition').waitFor()
  const polar = (await snapshot()).entities.find((entity) => entity.id === second.id)
  check(polar.latitudeDegrees === 90 && polar.longitudeDegrees === 0, 'Reposition failed to canonicalize the pole')

  async function placeVehicle(kind, latitude, longitude, height) {
    await button('Place fixture').click()
    await label('Fixture type').selectOption(kind)
    await setCoordinate(latitude, longitude)
    if (height) await label('Ellipsoid height (km)').fill(String(height))
    await button('Confirm placement').click()
    await button('Set destination').click()
    await setCoordinate(latitude, longitude > 0 ? -179.5 : longitude + 1)
    await button('Issue movement order').click()
    await button('Set destination').waitFor()
  }

  await placeVehicle('groundVehicle', 1, 179.5, 0)
  await placeVehicle('atmosphericVehicle', 12, -20, 3)
  const ordered = await snapshot()
  const aircraft = ordered.entities.find((entity) => entity.kind === 'atmosphericVehicle')
  const ground = ordered.entities.find((entity) => entity.kind === 'groundVehicle')
  check(aircraft.heightKm === 3 && aircraft.movement && ground.movement, 'Vehicle orders or altitude were not stored')
  await label('Advance interval').selectOption('Real time')
  await label('Processing mode').selectOption('Continuous')
  const clockBefore = await page.locator('.clock strong').innerText()
  await button('▶ Play').click()
  await visible(button('■ Stop'))
  await page.waitForFunction((before) => document.querySelector('.clock strong')?.textContent !== before, clockBefore)
  await button('■ Stop').click()
  await visible(button('▶ Play'))
  const paused = await snapshot()
  check(!paused.running, 'Real-time stop did not pause the campaign')
  check(paused.entities.find((entity) => entity.id === ground.id).longitudeDegrees !== ground.longitudeDegrees,
    'Ground fixture did not move in real time')
  await label('Processing mode').selectOption('Once')
  await label('Advance interval').selectOption('30 days')
  await button('▶ Play').click()
  await visible(page.getByText('Advance complete', { exact: true }))
  const arrived = await snapshot()
  check(BigInt(arrived.elapsedTicks) - BigInt(paused.elapsedTicks) === 2_592_000n * 10_000_000n, 'Long advance used a different clock')
  check(arrived.entities.every((entity) => !entity.movement), 'Movement stayed active after both destinations were reached')
  check(Math.abs(arrived.entities.find((entity) => entity.id === ground.id).longitudeDegrees + 179.5) < 1e-8,
    'Ground fixture did not arrive across the longitude seam')
  page.off('request', countSystemPolls)
  check(systemPolls === 0, 'The planetary workspace polled the full system snapshot')
  check((await snapshot('/api/lab')).world.elapsedTicks === arrived.elapsedTicks, 'System and planetary elapsed time diverged')

  await page.reload()
  await visible(button('Installation 1'))
  check((await snapshot()).entities.length === 4, 'Reopening the workspace lost placed fixtures')
  check(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth), 'Workspace overflowed in this viewport')
  await page.getByRole('link', { name: '← System Lab' }).click()
  await visible(openWorkspace)
  await button('Jupiter').click()
  await visible(page.getByText('Planetary placement unavailable for this body.', { exact: true }))
  check(await openWorkspace.count() === 0, 'Jupiter offered a placement workspace')
  await page.goto(`${address.origin}/?body=planet-jupiter`)
  await visible(page.getByText('Planetary placement is unavailable on Jupiter.', { exact: true }))
  check(await page.locator('canvas').count() === 0, 'An unsupported body rendered a solid map')
  check(!errors.length, `Browser errors: ${errors.join(', ')}`)
  return 'PLANETARY_BROWSER_OK'
}
