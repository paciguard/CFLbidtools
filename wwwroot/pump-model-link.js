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

export function matchingModel(models, pump) {
  return models.find(model => model.selection?.some(reference =>
    reference.family === pump.family && reference.size === pump.size &&
    (reference.xSubtype ?? '') === (pump.xSubtype ?? '')));
}
