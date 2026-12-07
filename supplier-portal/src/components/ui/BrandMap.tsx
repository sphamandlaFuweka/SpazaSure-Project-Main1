import { useEffect, useRef, useState } from 'react';
import { TileLayer, useMap, CircleMarker } from 'react-leaflet';
import L, { type LatLngBoundsExpression, type LatLngExpression } from 'leaflet';
import { LocateFixed, Maximize2, Minimize2, Minus, Plus, Scan } from 'lucide-react';
import clsx from 'clsx';

/** South Africa with a little room around its borders (south-west and north-east corners). */
export const SOUTH_AFRICA_BOUNDS: LatLngBoundsExpression = [[-35.5, 15.8], [-21.6, 33.6]];

/**
 * Props for every MapContainer. The map moves freely and smoothly (no hard lock to the
 * country's border: that forced Leaflet to zoom in and out by itself on large screens),
 * zooms in half steps, and uses SpazaSure's own controls (see MapControls).
 */
export const SOUTH_AFRICA_MAP = {
  minZoom: 4,
  maxZoom: 19,
  zoomSnap: 0.5,
  zoomDelta: 0.5,
  wheelPxPerZoomLevel: 110,
  zoomControl: false,
  worldCopyJump: false,
} as const;

/**
 * OpenStreetMap tiles tinted in SpazaSure navy (the `brand-map-tint` filter in index.html,
 * applied by the `.brand-map` class in index.css): light land, blue water, navy text.
 */
export function BrandTileLayer() {
  return (
    <TileLayer
      className="brand-map"
      attribution='&copy; <a href="https://www.openstreetmap.org/copyright">OpenStreetMap</a> contributors'
      url="https://{s}.tile.openstreetmap.org/{z}/{x}/{y}.png"
      maxZoom={19}
      maxNativeZoom={19}
    />
  );
}

/**
 * Keeps the map the right size: when the sidebar collapses, the window changes or the page's
 * entrance animation ends, Leaflet re-measures (otherwise tiles end up misplaced or grey).
 */
export function MapAutoResize() {
  const map = useMap();
  useEffect(() => {
    const el = map.getContainer();
    const fix = () => map.invalidateSize({ pan: false });
    const observer = new ResizeObserver(fix);
    observer.observe(el);
    const late = window.setTimeout(fix, 450);
    return () => { observer.disconnect(); window.clearTimeout(late); };
  }, [map]);
  return null;
}

/**
 * Floating map buttons, like ride-hailing apps: zoom in and out, show where I am, fit
 * everything (when [onFit] is given) and full screen.
 */
export function MapControls({ onFit, fitLabel = 'Show all' }: { onFit?: () => void; fitLabel?: string }) {
  const map = useMap();
  const ref = useRef<HTMLDivElement>(null);
  const [me, setMe] = useState<LatLngExpression | null>(null);
  const [locating, setLocating] = useState(false);
  const [full, setFull] = useState(false);

  // Clicks and scrolls on the buttons must not move the map
  useEffect(() => {
    if (!ref.current) return;
    L.DomEvent.disableClickPropagation(ref.current);
    L.DomEvent.disableScrollPropagation(ref.current);
  }, []);

  useEffect(() => {
    const onChange = () => {
      setFull(document.fullscreenElement === map.getContainer().parentElement);
      window.setTimeout(() => map.invalidateSize({ pan: false }), 50);
    };
    document.addEventListener('fullscreenchange', onChange);
    return () => document.removeEventListener('fullscreenchange', onChange);
  }, [map]);

  const locate = () => {
    if (!navigator.geolocation) return;
    setLocating(true);
    navigator.geolocation.getCurrentPosition(
      (pos) => {
        const here: LatLngExpression = [pos.coords.latitude, pos.coords.longitude];
        setMe(here);
        map.flyTo(here, Math.max(map.getZoom(), 15), { duration: 0.8 });
        setLocating(false);
      },
      () => setLocating(false),
      { enableHighAccuracy: true, timeout: 10_000 },
    );
  };

  const toggleFull = () => {
    const box = map.getContainer().parentElement;
    if (!box) return;
    if (document.fullscreenElement) document.exitFullscreen();
    else box.requestFullscreen?.();
  };

  const btn = 'flex h-10 w-10 items-center justify-center text-[#25449A] hover:bg-[#EEF2FF] transition-colors disabled:opacity-50';
  return (
    <>
      {me && (
        <CircleMarker center={me} radius={8}
          pathOptions={{ color: '#ffffff', weight: 3, fillColor: '#2563EB', fillOpacity: 1 }} />
      )}
      <div ref={ref} className="absolute bottom-6 right-4 z-[500] flex flex-col gap-2">
        <div className="overflow-hidden rounded-2xl bg-white shadow-lg shadow-slate-900/15 ring-1 ring-black/5">
          <button type="button" className={btn} aria-label="Zoom in" title="Zoom in" onClick={() => map.zoomIn(1)}><Plus size={18} /></button>
          <div className="h-px bg-slate-100" />
          <button type="button" className={btn} aria-label="Zoom out" title="Zoom out" onClick={() => map.zoomOut(1)}><Minus size={18} /></button>
        </div>
        <div className="overflow-hidden rounded-2xl bg-white shadow-lg shadow-slate-900/15 ring-1 ring-black/5">
          <button type="button" className={clsx(btn, locating && 'animate-pulse')} aria-label="Show where I am" title="Where I am"
            onClick={locate} disabled={locating}><LocateFixed size={18} /></button>
          {onFit && (
            <>
              <div className="h-px bg-slate-100" />
              <button type="button" className={btn} aria-label={fitLabel} title={fitLabel} onClick={onFit}><Scan size={18} /></button>
            </>
          )}
          <div className="h-px bg-slate-100" />
          <button type="button" className={btn} aria-label={full ? 'Exit full screen' : 'Full screen'} title={full ? 'Exit full screen' : 'Full screen'}
            onClick={toggleFull}>{full ? <Minimize2 size={17} /> : <Maximize2 size={17} />}</button>
        </div>
      </div>
    </>
  );
}
