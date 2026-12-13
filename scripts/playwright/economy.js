async (page) => {
  const base = new URL(page.url()).origin
  const response = await page.request.post(base + '/api/universe/campaigns/new', {
    headers: { Origin: base },
    data: {
      displayName: 'Economy browser regression',
      presetId: 'sol-industrialization',
      seedHex: '6f46d93b26a84ab896b7f1f320cade89',
    },
  })
  if (!response.ok()) throw new Error(await response.text())
  const { campaign } = await response.json()
  const button = (scope, name) => scope.getByRole('button', { name, exact: true })
  const heading = (name) => page.getByRole('heading', { name, exact: true })
  const desktop = page.getByRole('navigation', { name: 'Campaign views' })
  const mobile = page.getByRole('navigation', { name: 'Mobile campaign navigation' })
  const onRoute = (view) => page.waitForURL((url) =>
    url.pathname === '/campaign/' + view &&
    url.searchParams.get('family') === 'seeded' &&
    url.searchParams.get('campaign') === campaign.id,
  )
  const summaryResponse = (atTicks) => page.waitForResponse(async (res) =>
    new URL(res.url()).pathname === '/api/universe/economy/summary' &&
    res.request().method() === 'GET' &&
    (atTicks === undefined || (res.ok() && (await res.json()).atTicks === atTicks)),
    { timeout: 15000 },
  )
  const enterEconomy = async (nav) => {
    const [result] = await Promise.all([
      summaryResponse(),
      (async () => {
        await button(nav, 'Economy').click()
        await onRoute('economy')
        await heading('Empire Industrial Overview').waitFor({ timeout: 10000 })
      })(),
    ])
    if (!result.ok()) throw new Error(await result.text())
    return result.json()
  }
  const clockCommand = (operation) => page.waitForResponse((res) =>
    new URL(res.url()).pathname === '/api/universe/clock/command' &&
    res.request().postDataJSON()?.operation === operation,
    { timeout: 10000 },
  )

  await page.setViewportSize({ width: 1440, height: 900 })
  await page.goto(base + '/campaign/map?family=seeded&campaign=' + campaign.id)
  const overview = await enterEconomy(desktop)
  const luna = overview.summary.bodies.find((body) => body.bodyId === 'moon-moon')
  if (!luna?.facilityCount || !overview.summary.commodities.length)
    throw new Error('The Sol fixture should return Luna facilities and commodities.')
  const bodies = heading('Populated Bodies & Stations').locator('xpath=ancestor::section')
  await bodies.getByText('Lunar Base Alpha', { exact: true }).waitFor()

  const clock = page.getByRole('region', { name: 'Simulation time controls' })
  const configured = clockCommand('configure')
  await clock.getByLabel('Advance interval').selectOption('5')
  const configuration = await configured
  if (!configuration.ok()) throw new Error(await configuration.text())
  const before = await configuration.json()
  if (before.mode !== 'once') throw new Error('The disposable clock should start in Once mode.')
  const expectedTicks = (BigInt(before.atTicks) + 50_000_000n).toString()
  const [advance] = await Promise.all([
    clockCommand('play'),
    summaryResponse(expectedTicks),
    button(clock, '▶ Play').click(),
  ])
  if (!advance.ok()) throw new Error(await advance.text())
  const elapsed = clock.getByText('D000 00:00:05', { exact: true })
  await elapsed.waitFor()
  await button(clock, '▶ Play').waitFor()
  const status = await page.request.get(base + '/api/universe/status')
  if (!status.ok()) throw new Error(await status.text())
  const after = await status.json()
  if (after.running || after.atTicks !== expectedTicks)
    throw new Error('Economy clock failed to advance five seconds and stop.')

  const openBody = async (link, body, name) => {
    await link.click()
    await onRoute('details')
    const url = new URL(page.url())
    if (url.searchParams.get('system') !== body.systemId || url.searchParams.get('object') !== body.bodyId)
      throw new Error('The body inspection link opened the wrong target.')
    await heading(name).waitFor({ timeout: 10000 })
    await button(page, '← Back to Map').waitFor()
  }
  const bodyRow = (name) => bodies.getByText(name, { exact: true }).locator('xpath=ancestor::div[contains(@class, "shell-row")][1]')
  const staryard = overview.summary.bodies.find((body) => body.bodyId === 'station-staryard')
  if (!staryard?.isOrbital) throw new Error('The Sol fixture should return Earth Staryard.')
  for (const [label, body, name] of [['Moon', luna, 'Moon'], ['Staryard', staryard, 'Earth Staryard']]) {
    await openBody(button(bodyRow(label), 'Open Body →'), body, name)
    await page.goBack()
    await onRoute('economy')
    await heading('Empire Industrial Overview').waitFor()
  }

  await button(page, 'Engineering & Tech').click()
  await onRoute('engineering')
  await page.getByRole('tab', { name: 'Tech Graph', exact: true }).click()
  const lab = page.getByRole('combobox', { name: 'Research Lab', exact: true })
  await lab.waitFor()
  const selectedLabName = () => lab.evaluate((select) => select.selectedOptions[0]?.label)
  if (await selectedLabName() !== 'Lunar Base Alpha')
    throw new Error('The lab picker should select Lunar Base Alpha by name.')

  const deepDrilling = page.getByText('Deep Subterranean Drilling', { exact: true }).locator('xpath=../..')
  const startResearch = button(deepDrilling, 'Start Research')
  const [started] = await Promise.all([
    page.waitForResponse((res) => new URL(res.url()).pathname === '/api/universe/engineering/research/start'),
    startResearch.click(),
  ])
  if (!started.ok()) throw new Error(await started.text())
  if ((await started.json()).researchOrder?.techId !== 'deep-drilling')
    throw new Error('The selected lab should start Deep Subterranean Drilling.')
  await lab.locator('option').filter({ hasText: 'Lunar Base Alpha (Busy)' }).waitFor({ state: 'attached' })
  if (await selectedLabName() !== 'Lunar Base Alpha (Busy)' || await page.getByRole('button', { name: 'Start Research', exact: true }).first().isEnabled())
    throw new Error('The selected lab should stay selected and block new projects while busy.')

  await enterEconomy(desktop)
  await button(desktop, 'Event History').click()
  await onRoute('events')
  await heading('Event History').waitFor()
  await enterEconomy(desktop)
  await button(page, '← Back to Map').click()
  await onRoute('map')

  await page.setViewportSize({ width: 402, height: 874 })
  await enterEconomy(mobile)
  const reopened = summaryResponse(expectedTicks)
  await page.reload()
  await reopened
  await heading('Empire Industrial Overview').waitFor()
  await elapsed.waitFor()
  await button(page, 'Engineering & Tech').click()
  await onRoute('engineering')
  await page.getByRole('tab', { name: 'Tech Graph', exact: true }).click()
  await lab.waitFor()
  if (await selectedLabName() !== 'Lunar Base Alpha (Busy)')
    throw new Error('The lab picker should show the active project after reloading at phone width.')
  return 'ECONOMY_BROWSER_OK'
}
