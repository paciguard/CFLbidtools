let pending;

export function pumpModelCatalog() {
  pending ??= fetch('/pump-models/catalog.json')
    .then(response => {
      if (!response.ok) throw new Error('HTTP ' + response.status);
      return response.json();
    })
    .then(catalog => {
      if (catalog.schema !== 1 || catalog.units !== 'm' || !catalog.assets || !catalog.models?.length)
        throw new Error('Unsupported pump model catalog.');
      return catalog;
    }).catch(error => { pending = undefined; throw error; });
  return pending;
}

const xCadSeries = { XA: 'ZA', XE: 'ZE', XF: 'ZF' };

export function matchingModel(models, pump) {
  const explicit = models.find(model => model.selection?.some(reference =>
    reference.family === pump.family && reference.size === pump.size &&
    (reference.xSubtype ?? '') === (pump.xSubtype ?? '')));
  if (explicit) return explicit;
  const series = pump.family === 'X' || pump.family === 'Z' ? xCadSeries[pump.xSubtype] : pump.family;
  if (!['ZA', 'ZE', 'ZF'].includes(series)) return;
  return models.find(model => model.kind === 'pump' && model.series === series && model.size === pump.size);
}

let dimensionsPending;
export function pumpDimensionReferences() {
  dimensionsPending ??= fetch('/pump-models/dimension-references.json')
    .then(response => {
      if (!response.ok) throw new Error('HTTP ' + response.status);
      return response.json();
    })
    .then(data => {
      if (data.schema !== 1 || data.units !== 'mm' || !data.references)
        throw new Error('Unsupported pump dimension references.');
      return data.references;
    }).catch(() => { dimensionsPending = undefined; return null; });
  return dimensionsPending;
}
