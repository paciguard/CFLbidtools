const toleranceMm = 0.02;

function shaftDimension(series, edition, bearing, values) {
  const unit = /^Z(7|8|10)-LK[0-8]-(QWL|QFL|QSL)$/.exec(bearing ?? '');
  if (!unit || Number(unit[1]) !== edition) return null;
  const cooling = unit[2];
  let key;
  if (series === 'ZA' && edition === 7 && cooling !== 'QFL') key = 'f';
  else if (series === 'ZE' && edition === 8) key = cooling === 'QFL' ? 'f (long)' : 'f';
  else if ((series === 'ZE' || series === 'ZF') && edition === 10) key = 'f (long)';
  else return null;

  const expected = values?.[key];
  return Number.isFinite(expected) && expected > 0
    ? { symbol: key === 'f' ? 'f' : 'f*', column: key === 'f' ? 'F' : 'G', expected }
    : null;
}

function matchesShaft(dimension, measured) {
  return dimension != null && Number.isFinite(measured) &&
    Math.abs(dimension.expected - measured) < toleranceMm;
}

module.exports = { shaftDimension, matchesShaft };
