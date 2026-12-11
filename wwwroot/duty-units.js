// Factors and display offsets convert to m³/h, m, kg/m³, and °C.
const units = {
  metric: { flow: ['m³/h', 1], head: ['m', 1], density: ['kg/m³', 1], temperature: ['°C', 1] },
  us: { flow: ['US gpm', 0.003785411784 * 60], head: ['ft', 0.3048],
    density: ['lb/ft³', 0.45359237 / (0.3048 ** 3)], temperature: ['°F', 5 / 9, 32] }
};
const fields = ['flow', 'secondaryFlow', 'head', 'density', 'npsha', 'temperature'];
const sharedMeasure = { secondaryFlow: 'flow', npsha: 'head' };
const storageKey = 'cfl.dutyUnits';
const densityStorageKey = 'cfl.densityUnit';
const temperatureStorageKey = 'cfl.temperatureUnit';
const viscosityStorageKey = 'cfl.viscosityUnit';
const displayValue = value => String(Number(value.toPrecision(10)));
const reportNumber = new Intl.NumberFormat('en-US', { maximumFractionDigits: 2 });

export function mountDutyUnits(form) {
  const select = form.querySelector('#duty-units');
  const densitySelect = form.querySelector('#density-unit');
  const temperatureSelect = form.querySelector('#temperature-unit');
  const viscositySelect = form.querySelector('#viscosity-unit');
  const inputs = form.elements;
  const minimum = Object.fromEntries(fields.filter(name => inputs[name].min !== '').map(name => [name, Number(inputs[name].min)]));
  const written = new Map();
  let system = 'metric';
  let densitySystem = 'metric';
  let temperatureSystem = 'metric';
  let viscosityUnit = localStorage.getItem(viscosityStorageKey) === 'cSt' ? 'cSt' : 'cP';
  viscositySelect.value = viscosityUnit;
  const measure = name => units[name === 'temperature' ? temperatureSystem : name === 'density' ? densitySystem : system]
    [sharedMeasure[name] ?? name];
  const fromMetric = (name, value) => {
    const [, factor, offset = 0] = measure(name);
    return value / factor + offset;
  };

  function readUnits() {
    return Object.fromEntries(fields.map(name => {
      const input = inputs[name];
      const previous = written.get(name);
      const [, factor, offset = 0] = measure(name);
      const value = input.value === previous?.display ? previous.metric :
        input.value ? (input.valueAsNumber - offset) * factor : null;
      return [name, value];
    }));
  }

  function writeUnits(duty) {
    for (const name of fields) {
      const metric = duty[name] ?? null;
      const input = inputs[name];
      input.value = metric == null ? '' : displayValue(fromMetric(name, metric));
      // Keep the precise metric value while the converted display is unchanged.
      written.set(name, { display: input.value, metric });
    }
  }

  // The API and saved duties store dynamic viscosity in cP; density here is always kg/m³.
  function readCp(density) {
    const input = inputs.viscosityCp;
    if (!input.value) return null;
    const previous = written.get('viscosityCp');
    if (input.value === previous?.display && (viscosityUnit === 'cP' || previous.density === density))
      return previous.cp;
    if (viscosityUnit === 'cP') return input.valueAsNumber;
    return density > 0 ? input.valueAsNumber * density / 1000 : null;
  }

  function writeCp(cp, density) {
    const value = viscosityUnit === 'cP' || cp == null ? cp : density > 0 ? cp * 1000 / density : null;
    inputs.viscosityCp.value = value == null ? '' : displayValue(value);
    written.set('viscosityCp', { display: inputs.viscosityCp.value, cp, density });
  }

  function read() {
    const duty = readUnits();
    return { ...duty, viscosityCp: readCp(duty.density) };
  }

  function write(duty) {
    writeUnits(duty);
    writeCp(duty.viscosityCp, duty.density);
  }

  function show(next, nextDensity, nextTemperature) {
    const duty = readUnits();
    system = next === 'us' ? 'us' : 'metric';
    densitySystem = nextDensity === 'us' ? 'us' : 'metric';
    temperatureSystem = nextTemperature === 'us' ? 'us' : 'metric';
    select.value = system;
    densitySelect.value = densitySystem;
    temperatureSelect.value = temperatureSystem;
    for (const name of fields) {
      const unitLabel = form.querySelector('#duty-' + name + '-unit');
      if (unitLabel) unitLabel.textContent = measure(name)[0];
      if (Object.hasOwn(minimum, name)) inputs[name].min = displayValue(fromMetric(name, minimum[name]));
    }
    writeUnits(duty);
  }

  show(localStorage.getItem(storageKey), localStorage.getItem(densityStorageKey), localStorage.getItem(temperatureStorageKey));
  select.addEventListener('change', () => {
    show(select.value, densitySystem, temperatureSystem);
    localStorage.setItem(storageKey, system);
  });
  densitySelect.addEventListener('change', () => {
    show(system, densitySelect.value, temperatureSystem);
    localStorage.setItem(densityStorageKey, densitySystem);
  });
  temperatureSelect.addEventListener('change', () => {
    show(system, densitySystem, temperatureSelect.value);
    localStorage.setItem(temperatureStorageKey, temperatureSystem);
  });
  viscositySelect.addEventListener('change', () => {
    if (inputs.viscosityCp.value && !inputs.density.reportValidity()) {
      viscositySelect.value = viscosityUnit;
      return;
    }
    const density = readUnits().density;
    const cp = readCp(density);
    viscosityUnit = viscositySelect.value;
    writeCp(cp, density);
    localStorage.setItem(viscosityStorageKey, viscosityUnit);
  });
  return { read, write, format(name, value) {
    return reportNumber.format(fromMetric(name, value)) + ' ' + measure(name)[0];
  }, get system() { return system; } };
}
