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
  const ship = (state, id) => state.world.objects.find((object) => object.id === id)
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

  const plotAndCommit = async (shipId, destinationId, arrivalKind) => {
    const before = await snapshot()
    await order('Plot Course').click()
    const editor = page.getByRole('region', { name: 'Course plotting' })
    await editor.getByLabel('Course destination').selectOption(destinationId)
    await visible(editor.getByRole('button', { name: /^Fastest/ }))
    const afterPreview = await snapshot()
    check(afterPreview.revision === before.revision && !ship(afterPreview, shipId).flightPlan,
      'Reviewing a plot must not add a flight plan or change the campaign')
    const commit = await command(editor.getByRole('button', { name: 'Issue Order' }), 'commit-course', shipId)
    const object = ship(commit.state, shipId)
    const plan = object.flightPlan
    const missionStatus = shipId === 'ship-pathfinder' ? commit.state.world.ship
      : shipId === 'ship-sundiver' ? commit.state.world.solarSail : object.shipStatus
    check(commit.fields.previewId && missionStatus.destinationId === destinationId &&
      plan?.arrivalKind === arrivalKind && plan.arrivalTicks === missionStatus.arrivalTicks,
      'Confirmation must publish the selected ship’s committed plan and mission')
    await visible(timeline)
    return plan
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

  await plotAndCommit('ship-pathfinder', 'planet-earth', 'approach')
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
  const surveyorPlan = await plotAndCommit('ship-surveyor', 'planet-mars', 'approach')
  await visible(mission.getByText('Mars', { exact: true }))
  await visible(timeline.getByText('Braking burn', { exact: true }))
  check(surveyorPlan.phases.some(({ kind }) => kind === 'departure-burn') &&
    surveyorPlan.phases.some(({ kind }) => kind === 'braking-burn') &&
    surveyorPlan.propellantAtArrivalKg > 0 && surveyorPlan.propellantAtArrivalKg < 6000,
    'Surveyor must show its own burns and an authoritative argon reserve')
  const surveyorCancel = await command(cancel, 'cancel-travel', 'ship-surveyor')
  check(!ship(surveyorCancel.state, 'ship-surveyor').flightPlan &&
    Boolean(ship(surveyorCancel.state, 'ship-pathfinder').flightPlan), 'Cancel only clears the selected ship plan')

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
  check(!ship(trim.state, 'ship-sundiver').flightPlan, 'A manual trim should not create a destination flight plan')
  await command(order('Feather sail now'), 'feather-sail', 'ship-sundiver')
  await visible(status.filter({ hasText: /sail feathered/i }))

  await button('Pathfinder').click()
  await visible(name('Pathfinder'))
  await command(cancel, 'cancel-travel', 'ship-pathfinder')
  const second = 10_000_000n
  const day = 86_400n * second
  await page.getByLabel('Processing mode').selectOption('once')
  await page.getByLabel('Advance interval').selectOption('2592000')
  await button('▶ Play').click()
  await visible(page.locator('.clock').getByText('D030 00:00:00', { exact: true }))
  const advanced = await snapshot()
  check(!advanced.running && advanced.world.elapsedTicks === (30n * day).toString(),
    'The real sail fixture starts at a paused day 30')

  await button('Sundiver').click()
  const sailPlan = await plotAndCommit('ship-sundiver', 'planet-earth', 'flyby')
  await visible(mission.getByText('Earth', { exact: true }))
  await visible(inspector.getByText('Gravity primary', { exact: true }))
  await visible(timeline.getByText('Sail trim', { exact: true }).first())
  await visible(timeline.getByText('Feathered coast', { exact: true }).first())
  check(sailPlan.phases.some(({ kind, angleDegrees }) => kind === 'sail-trim' && Number.isFinite(angleDegrees)) &&
    !sailPlan.phases.some(({ kind }) => kind.endsWith('-burn')) && sailPlan.propellantAtArrivalKg == null,
    'Sundiver must show timed trim and coast with no rocket burns or reserve')
  check(await timeline.getByText(/Projected .* at arrival/i).count() === 0, 'Sundiver has no propellant readout')

  // Exercise an extreme duration ratio without calculating an artificial trajectory in the game.
  const departure = 3500n * day
  const braking = departure + 400n * day + 38n * second
  const arrival = braking + 19n * second
  let displayedDistanceKm = 0.042
  await page.route('**/api/lab', async (route) => {
    const response = await route.fetch()
    const state = await response.json()
    state.world.elapsedTicks = (departure + 250n * day).toString()
    const pathfinder = ship(state, 'ship-pathfinder')
    pathfinder.navigation.hasCourse = true
    Object.assign(pathfinder.shipStatus ?? state.world.ship, {
      status: 'Underway',
      destinationId: 'planet-earth',
      arrivalKind: 'approach',
      arrivalTicks: arrival.toString(),
      remainingDistanceKm: displayedDistanceKm,
    })
    const coast = departure + 38n * second
    pathfinder.flightPlan = {
      startTicks: departure.toString(),
      arrivalTicks: arrival.toString(),
      arrivalKind: 'approach',
      phases: [
        { kind: 'departure-burn', startTicks: departure.toString(), endTicks: coast.toString() },
        { kind: 'coast', startTicks: coast.toString(), endTicks: braking.toString() },
        { kind: 'braking-burn', startTicks: braking.toString(), endTicks: arrival.toString() },
      ],
      propellantAtArrivalKg: 18_500,
    }
    await route.fulfill({ response, json: state })
  })
  const distanceValue = inspector.locator('.spacecraft-telemetry div')
    .filter({ has: page.getByText('Distance to arrival', { exact: true }) }).locator('dd')
  for (const [distance, unit] of [[0.042, 'm'], [214825.53, 'km'], [120000000, 'AU']]) {
    displayedDistanceKm = distance
    await page.reload()
    await visible(distanceValue)
    check((await distanceValue.innerText()).match(new RegExp('\\s' + unit + '$')),
      `Expected ${unit} for ${distance} km`)
  }

  await checkWidth(320)
  await checkWidth(430)
  await checkWidth(402)
  const rail = timeline.locator('.spacecraft-phase-rail')
  await visible(rail)
  check(await rail.locator('.spacecraft-phase-card[aria-current="step"]').getByText('Transfer coast', { exact: true }).isVisible(),
    'The middle of a long voyage must mark the transfer coast as current')
  const burnTimes = await rail.locator('time[datetime]').evaluateAll((nodes) => nodes.map((node) => node.dateTime))
  check(burnTimes.includes('PT38S') && burnTimes.includes('PT19S'),
    'Both short burns must have readable duration labels on the long voyage')
  await rail.scrollIntoViewIfNeeded()
  const readOffset = () => rail.evaluate((element) => element.scrollLeft)
  const nowOffset = await readOffset()
  const bounds = await rail.boundingBox()
  check(bounds && nowOffset > 0, 'The current card must be automatically centered with room to scrub')

  const cdp = await page.context().newCDPSession(page)
  await cdp.send('Emulation.setTouchEmulationEnabled', { enabled: true, maxTouchPoints: 1 })
  const x = Math.round(bounds.x + bounds.width * 0.72)
  const y = Math.round(bounds.y + bounds.height * 0.45)
  await cdp.send('Input.dispatchTouchEvent', { type: 'touchStart', touchPoints: [{ x, y }] })
  await cdp.send('Input.dispatchTouchEvent', { type: 'touchMove', touchPoints: [{ x: x - 40, y }] })
  await cdp.send('Input.dispatchTouchEvent', { type: 'touchMove', touchPoints: [{ x: x - 112, y }] })
  check(await readOffset() > nowOffset + 30, 'A finger swipe should browse towards the braking burn')
  await cdp.send('Input.dispatchTouchEvent', { type: 'touchEnd', touchPoints: [] })
  await page.waitForFunction((offset) =>
    Math.abs(document.querySelector('.spacecraft-phase-rail').scrollLeft - offset) < 4, nowOffset)
  await cdp.detach()
  await rail.press('ArrowRight')
  check(await readOffset() > nowOffset, 'Keyboard navigation should also browse the next phase')
  await rail.press('Home')
  await page.waitForFunction((offset) =>
    Math.abs(document.querySelector('.spacecraft-phase-rail').scrollLeft - offset) < 4, nowOffset)
  await timeline.screenshot({ path: 'output/playwright/inspector-long-voyage-phone.png' })

  await page.unroute('**/api/lab')
  check(errors.length === 0, errors.join(', '))
  return 'SPACECRAFT_INSPECTOR_BROWSER_OK'
}
