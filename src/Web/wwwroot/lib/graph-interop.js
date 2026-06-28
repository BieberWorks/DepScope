// ES module — loaded via IJSRuntime.InvokeAsync("import", "./lib/graph-interop.js")
// Requires cytoscape, dagre, cytoscape-dagre loaded via <script> tags in index.html.

// ─── Node style constants ────────────────────────────────────────────────────

const ORIGIN_COLORS = {
  internal:   '#2196f3',  // primary blue
  firstparty: '#9c27b0',  // purple/secondary
  thirdparty: '#607d8b',  // blue-grey, muted
};

const ORIGIN_SHAPES = {
  internal:   'rectangle',
  firstparty: 'diamond',
  thirdparty: 'ellipse',
};

// ─── Instance registry ────────────────────────────────────────────────────────

// elementId → { cy, persistKey, currentArrangement, livePositions, clickDirection,
//               clickTransitive, lastTappedId, baseIds, visibleKinds, visibleOrigins }
const instances = new Map();

const DIM_OPACITY_KEY = 'depscope.graph.dimOpacity';

function loadDimOpacity() {
  try { const v = parseFloat(localStorage.getItem(DIM_OPACITY_KEY)); return isNaN(v) ? 0.25 : v; }
  catch { return 0.25; }
}

let dimOpacity = loadDimOpacity();

// ─── localStorage helpers ─────────────────────────────────────────────────────

function layoutStorageKey(pk) { return `depscope.graph.layout.${pk}`; }
function posKey(pk, arr) { return `depscope.graph.pos.${pk}.${arr}`; }

function loadPositionsForArrangement(pk, arr) {
  try { const raw = localStorage.getItem(posKey(pk, arr)); return raw ? JSON.parse(raw) : null; }
  catch { return null; }
}

function savePositionsToStorage(pk, arr, livePositions) {
  try {
    const pos = {};
    livePositions.forEach((p, id) => { pos[id] = p; });
    localStorage.setItem(posKey(pk, arr), JSON.stringify(pos));
  } catch { /* quota exceeded */ }
}

// ─── Position helpers ─────────────────────────────────────────────────────────

function captureLivePositions(inst) {
  inst.livePositions = new Map();
  inst.cy.nodes(':visible').forEach(n => {
    inst.livePositions.set(n.id(), { ...n.position() });
  });
}

function applyPresetFromLive(inst) {
  inst.cy.nodes().forEach(n => {
    const p = inst.livePositions.get(n.id());
    if (p) n.position(p);
  });
  inst.cy.layout({ name: 'preset' }).run();
}

// ─── Public API ───────────────────────────────────────────────────────────────

export function initGraph(elementId, dotNetRef, persistKey, layoutName) {
  const container = document.getElementById(elementId);
  if (!container) {
    console.warn(`[graph-interop] Element #${elementId} not found`);
    return;
  }

  const cy = cytoscape({
    container,
    style: buildStyle(),
    layout: { name: 'preset' },
    userZoomingEnabled: true,
    userPanningEnabled: true,
    boxSelectionEnabled: true,
    selectionType: 'additive',
  });

  let resolvedLayout;
  try { resolvedLayout = localStorage.getItem(layoutStorageKey(persistKey)) || layoutName || 'cose'; }
  catch { resolvedLayout = layoutName || 'cose'; }

  const savedForArrangement = loadPositionsForArrangement(persistKey, resolvedLayout);
  const initialLive = new Map();
  if (savedForArrangement) {
    Object.entries(savedForArrangement).forEach(([id, p]) => initialLive.set(id, p));
  }

  const inst = {
    cy,
    persistKey,
    currentArrangement: resolvedLayout,
    livePositions: initialLive,
    clickDirection: 'both',
    clickTransitive: false,
    lastTappedId: null,
    baseIds: new Set(),
    visibleKinds: null,
    visibleOrigins: null,
    visibleRelations: null,  // null = all; Set<string> = whitelist
  };
  instances.set(elementId, inst);

  // The container may have 0 width at init (Blazor first render / flex layout not
  // settled yet). Cytoscape would then render into a 0-width canvas forever. A
  // ResizeObserver keeps the canvas in sync and fits once the width first becomes real.
  let lastWidth = container.clientWidth;
  const ro = new ResizeObserver(() => {
    const i = instances.get(elementId);
    if (!i) return;
    const w = container.clientWidth;
    i.cy.resize();
    if (lastWidth === 0 && w > 0) i.cy.fit(undefined, 30);
    lastWidth = w;
  });
  ro.observe(container);
  inst.resizeObserver = ro;

  const onFullscreenChange = () => {
    const wrapper = document.fullscreenElement;
    let target;
    if (wrapper) {
      const cyDiv = wrapper.querySelector('div[id^="cy-"]');
      target = cyDiv ? instances.get(cyDiv.id) : null;
    } else {
      target = inst;
    }
    if (target) {
      setTimeout(() => {
        target.cy.resize();
        target.cy.animate({ fit: { padding: 30 } }, { duration: 150 });
      }, 80);
    }
  };
  document.addEventListener('fullscreenchange', onFullscreenChange);

  cy.on('dragfree', 'node', () => {
    const i = instances.get(elementId);
    if (!i) return;
    cy.nodes().forEach(n => i.livePositions.set(n.id(), { ...n.position() }));
  });

  cy.on('tap', 'node', (evt) => {
    const i = instances.get(elementId);
    if (!i) return;
    const t = evt.target;
    i.lastTappedId = t.id();
    dotNetRef.invokeMethodAsync('NodeClickedAsync', t.id());
    applyNodeTapHighlight(cy, t, i);
  });

  cy.on('tap', (evt) => {
    if (evt.target !== cy) return;
    const i = instances.get(elementId);
    if (!i) return;
    i.lastTappedId = null;
    dotNetRef.invokeMethodAsync('BackgroundTappedAsync');
    if (i.baseIds.size > 0) {
      applyBaseHighlight(cy, i.baseIds);
    } else {
      cy.elements().removeClass('highlighted dimmed');
    }
  });
}

export function setData(elementId, nodes, edges) {
  const inst = instances.get(elementId);
  if (!inst) return;
  const { cy } = inst;

  const elements = [
    ...nodes.map(n => ({
      data: {
        id: n.id,
        label: n.label,
        origin: n.origin || 'thirdparty',
        kind: n.kind || 'package',
        group: n.group || '',
        tier: n.tier || 0,
        isTest: n.isTest || false,
        inDegree: n.inDegree || 0,
      }
    })),
    ...edges.map(e => ({
      data: {
        id: `${e.source}->${e.target}`,
        source: e.source,
        target: e.target,
        kind: e.kind || 'package',
        relation: e.relation || 'direct',
      }
    })),
  ];

  cy.elements().remove();
  cy.add(elements);
  applyFilters(inst);

  const nodeIds = nodes.map(n => n.id);
  const allCoveredByLive = nodeIds.length > 0 &&
    nodeIds.every(id => inst.livePositions.has(id));

  if (allCoveredByLive) {
    applyPresetFromLive(inst);
  } else {
    const layout = buildLayout(cy, inst.currentArrangement);
    layout.one('layoutstop', () => captureLivePositions(inst));
    layout.run();
  }
}

export function setEdgeKindFilter(elementId, kinds) {
  const inst = instances.get(elementId);
  if (!inst) return;
  inst.visibleKinds = kinds == null ? null : new Set(kinds);
  applyFilters(inst);
}

export function setOriginFilter(elementId, origins) {
  const inst = instances.get(elementId);
  if (!inst) return;
  inst.visibleOrigins = origins == null ? null : new Set(origins);
  applyFilters(inst);
}

export function setRelationFilter(elementId, relations) {
  const inst = instances.get(elementId);
  if (!inst) return;
  inst.visibleRelations = relations == null ? null : new Set(relations);
  applyFilters(inst);
}

function applyFilters(inst) {
  const { cy, visibleKinds, visibleOrigins, visibleRelations } = inst;
  cy.nodes().forEach(n => {
    const originOk = !visibleOrigins || visibleOrigins.has(n.data('origin'));
    if (originOk) n.removeClass('origin-hidden');
    else n.addClass('origin-hidden');
  });
  cy.edges().forEach(e => {
    const kindOk     = !visibleKinds     || visibleKinds.has(e.data('kind'));
    const relationOk = !visibleRelations || visibleRelations.has(e.data('relation'));
    const srcHidden  = e.source().hasClass('origin-hidden');
    const tgtHidden  = e.target().hasClass('origin-hidden');
    if (kindOk && relationOk && !srcHidden && !tgtHidden) {
      e.removeClass('kind-hidden');
      e.removeClass('relation-hidden');
    } else {
      if (!kindOk || srcHidden || tgtHidden) e.addClass('kind-hidden');
      else e.removeClass('kind-hidden');
      if (!relationOk) e.addClass('relation-hidden');
      else e.removeClass('relation-hidden');
    }
  });
}

export function highlightNodes(elementId, ids) {
  const inst = instances.get(elementId);
  if (!inst) return;
  applyIdSetHighlight(inst.cy, new Set(ids));
}

export function resetHighlight(elementId) {
  const inst = instances.get(elementId);
  if (!inst) return;
  inst.cy.elements().removeClass('highlighted dimmed');
}

export function resetLayout(elementId) {
  const inst = instances.get(elementId);
  if (!inst) return;
  const layout = buildLayout(inst.cy, inst.currentArrangement);
  layout.one('layoutstop', () => captureLivePositions(inst));
  layout.run();
}

export function applyLayout(elementId, mode) {
  const inst = instances.get(elementId);
  if (!inst) return;
  inst.currentArrangement = mode;
  try { localStorage.setItem(layoutStorageKey(inst.persistKey), mode); } catch { }

  const saved = loadPositionsForArrangement(inst.persistKey, mode);
  const nodeIds = new Set(inst.cy.nodes().map(n => n.id()));
  const allCovered = saved !== null && nodeIds.size > 0 &&
    [...nodeIds].every(id => saved[id] !== undefined);

  if (allCovered) {
    inst.livePositions = new Map(Object.entries(saved));
    applyPresetFromLive(inst);
  } else {
    const layout = buildLayout(inst.cy, mode);
    layout.one('layoutstop', () => captureLivePositions(inst));
    layout.run();
  }
}

export function saveLayout(elementId) {
  const inst = instances.get(elementId);
  if (!inst) return;
  savePositionsToStorage(inst.persistKey, inst.currentArrangement, inst.livePositions);
}

export function setClickMode(elementId, direction, transitive) {
  const inst = instances.get(elementId);
  if (!inst) return;
  inst.clickDirection = direction;
  inst.clickTransitive = transitive;
  if (inst.lastTappedId) {
    const node = inst.cy.getElementById(inst.lastTappedId);
    if (node && node.length > 0) applyNodeTapHighlight(inst.cy, node, inst);
  }
}

export function setBaseHighlight(elementId, ids) {
  const inst = instances.get(elementId);
  if (!inst) return;
  inst.baseIds = new Set(ids);
  inst.lastTappedId = null;
  if (inst.baseIds.size === 0) inst.cy.elements().removeClass('highlighted dimmed');
  else applyBaseHighlight(inst.cy, inst.baseIds);
}

export function destroyGraph(elementId) {
  const inst = instances.get(elementId);
  if (!inst) return;
  try { inst.resizeObserver?.disconnect(); } catch { }
  try { inst.cy.destroy(); } catch { }
  instances.delete(elementId);
}

export function getPersistedLayout(persistKey) {
  try { return localStorage.getItem(layoutStorageKey(persistKey)) || null; } catch { return null; }
}

export function fitGraph(elementId) {
  const inst = instances.get(elementId);
  if (!inst) return;
  inst.cy.animate({ fit: { padding: 30 } }, { duration: 200 });
}

export function zoomByFactor(elementId, factor) {
  const inst = instances.get(elementId);
  if (!inst) return;
  inst.cy.animate({
    zoom: {
      level: inst.cy.zoom() * factor,
      renderedPosition: { x: inst.cy.width() / 2, y: inst.cy.height() / 2 }
    }
  }, { duration: 120 });
}

export function toggleFullscreen(wrapperId) {
  const el = document.getElementById(wrapperId);
  if (!el) return;
  if (document.fullscreenElement) document.exitFullscreen();
  else (el.requestFullscreen ? el.requestFullscreen() : (el.webkitRequestFullscreen && el.webkitRequestFullscreen()));
}

export function exportPng(elementId, filename) {
  const inst = instances.get(elementId);
  if (!inst) return;
  const bg = getComputedStyle(document.body).backgroundColor || '#ffffff';
  const data = inst.cy.png({ full: true, scale: 2, bg });
  const a = document.createElement('a');
  a.href = data;
  a.download = filename || 'graph.png';
  document.body.appendChild(a);
  a.click();
  a.remove();
}

export function setDimOpacity(elementId, value) {
  dimOpacity = value;
  try { localStorage.setItem(DIM_OPACITY_KEY, String(value)); } catch { }
  const inst = instances.get(elementId);
  if (inst) inst.cy.style().selector('.dimmed').style('opacity', value).update();
}

// ─── Internal helpers ─────────────────────────────────────────────────────────

function computeDirectedSet(cy, node, direction, transitive) {
  if (direction === 'depends') return transitive ? node.union(node.successors()) : node.union(node.outgoers());
  if (direction === 'used')    return transitive ? node.union(node.predecessors()) : node.union(node.incomers());
  return transitive ? node.union(node.successors()).union(node.predecessors()) : node.closedNeighborhood();
}

function applyNodeTapHighlight(cy, node, inst) {
  const focus = computeDirectedSet(cy, node, inst.clickDirection, inst.clickTransitive);
  if (inst.baseIds.size === 0) { applyCollectionHighlight(cy, focus); return; }
  applyCollectionHighlight(cy, focus);
}

function applyCollectionHighlight(cy, col) {
  cy.elements().removeClass('highlighted dimmed');
  const idSet = new Set(col.nodes().map(n => n.id()));
  cy.nodes().forEach(n => {
    if (idSet.has(n.id())) n.addClass('highlighted');
    else n.addClass('dimmed');
  });
  cy.edges().forEach(e => {
    if (idSet.has(e.source().id()) && idSet.has(e.target().id())) e.addClass('highlighted');
    else e.addClass('dimmed');
  });
}

function applyBaseHighlight(cy, baseIds) { applyIdSetHighlight(cy, baseIds); }

function applyIdSetHighlight(cy, idSet) {
  cy.elements().removeClass('highlighted dimmed');
  cy.nodes().forEach(n => {
    if (idSet.has(n.id())) n.addClass('highlighted');
    else n.addClass('dimmed');
  });
  cy.edges().forEach(e => {
    if (idSet.has(e.source().id()) && idSet.has(e.target().id())) e.addClass('highlighted');
    else e.addClass('dimmed');
  });
}

function buildLayout(cy, layoutName) {
  switch (layoutName) {
    case 'dagre':
      return cy.layout({ name: 'dagre', rankDir: 'TB', nodeSep: 60, rankSep: 80, padding: 20, animate: false });
    case 'dagre-lr':
      return cy.layout({ name: 'dagre', rankDir: 'LR', nodeSep: 60, rankSep: 80, padding: 20, animate: false });
    case 'breadthfirst':
      return cy.layout({ name: 'breadthfirst', directed: true, animate: false, fit: true, padding: 30, spacingFactor: 1.0 });
    case 'circle':
      return cy.layout({ name: 'circle', fit: true, padding: 20 });
    case 'concentric':
      return cy.layout({
        name: 'concentric', animate: false, fit: true, padding: 30, minNodeSpacing: 25,
        levelWidth: () => 1,
        concentric: n => 10 - (n.data('tier') || 0),
      });
    case 'grid':
      return cy.layout({ name: 'grid', avoidOverlap: true, padding: 20, fit: true });
    default: // 'cose'
      return cy.layout({
        name: 'cose', animate: false,
        nodeRepulsion: 10000, idealEdgeLength: 100, nodeOverlap: 20,
        gravity: 0.25, numIter: 1200, padding: 40, fit: true,
      });
  }
}

function buildStyle() {
  return [
    {
      selector: 'node',
      style: {
        'label': 'data(label)',
        'font-size': '11px',
        'text-valign': 'center',
        'text-halign': 'center',
        'width': 'label',
        'height': 'label',
        'padding': '10px',
        'shape': 'rectangle',
        'background-color': ORIGIN_COLORS.thirdparty,
        'color': '#fff',
        'text-wrap': 'wrap',
        'text-max-width': '130px',
        'border-width': 0,
      },
    },
    // Origin shapes + colors
    {
      selector: 'node[origin = "internal"]',
      style: {
        'shape': ORIGIN_SHAPES.internal,
        'background-color': ORIGIN_COLORS.internal,
        'font-size': '12px',
        'padding': '12px',
      },
    },
    {
      selector: 'node[origin = "firstparty"]',
      style: {
        'shape': ORIGIN_SHAPES.firstparty,
        'background-color': ORIGIN_COLORS.firstparty,
        'padding': '14px',
      },
    },
    {
      selector: 'node[origin = "thirdparty"]',
      style: {
        'shape': ORIGIN_SHAPES.thirdparty,
        'background-color': ORIGIN_COLORS.thirdparty,
        'opacity': 0.75,
      },
    },
    // Test projects — dashed border
    {
      selector: 'node[?isTest]',
      style: { 'border-width': 2, 'border-color': '#ffc107', 'border-style': 'dashed' },
    },
    // Edges
    {
      selector: 'edge',
      style: {
        'width': 1.5,
        'line-color': '#90a4ae',
        'target-arrow-color': '#90a4ae',
        'target-arrow-shape': 'triangle',
        'curve-style': 'bezier',
        'arrow-scale': 0.8,
      },
    },
    {
      selector: 'edge[kind = "project"]',
      style: { 'width': 2.5, 'line-color': '#42a5f5', 'target-arrow-color': '#42a5f5', 'line-style': 'solid' },
    },
    {
      selector: 'edge[kind = "package"]',
      style: { 'width': 1.0, 'line-color': '#78909c', 'target-arrow-color': '#78909c', 'line-style': 'solid' },
    },
    {
      selector: 'edge[relation = "transitive"]',
      style: { 'line-style': 'dotted', 'opacity': 0.5 },
    },
    {
      selector: 'edge.kind-hidden',
      style: { 'display': 'none' },
    },
    {
      selector: 'edge.relation-hidden',
      style: { 'display': 'none' },
    },
    {
      selector: 'node.origin-hidden',
      style: { 'display': 'none' },
    },
    {
      selector: 'node:selected',
      style: { 'border-width': 4, 'border-color': '#ffeb3b', 'border-opacity': 1, 'overlay-opacity': 0.1 },
    },
    {
      selector: '.highlighted',
      style: { 'opacity': 1, 'border-width': 3, 'border-color': '#ffeb3b' },
    },
    {
      selector: '.dimmed',
      style: { 'opacity': dimOpacity },
    },
  ];
}
