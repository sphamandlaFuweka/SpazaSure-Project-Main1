import { useState, useEffect, useCallback } from 'react';
import { useSearchParams } from 'react-router-dom';
import { Search, Eye, CheckCircle, XCircle, Truck, ShoppingCart, Clock, DollarSign, Loader2, Receipt, FileText, Undo2 } from 'lucide-react';
import toast from 'react-hot-toast';
import { format } from 'date-fns';
import clsx from 'clsx';
import { adminOrdersApi, invoicesApi } from '../../services/api';
import type { DeliveryDispute, Order, OrderStatus } from '../../types';
import { OrderStatusBadge, PaymentStatusBadge } from '../../components/ui';
import OrderDetailModal from '../orders/OrderDetailModal';
import OrderReceiptModal from '../orders/OrderReceiptModal';
import { shortOrderNumber } from '../../utils';

const statusTabs = [
  { value: 'all',        label: 'All Orders' },
  { value: 'pending',    label: 'Pending' },
  { value: 'processing', label: 'Processing' },
  { value: 'dispatched', label: 'Dispatched' },
  { value: 'delivered',  label: 'Delivered' },
  { value: 'disputed',   label: 'Disputed' },
  { value: 'cancelled',  label: 'Cancelled' },
];

export default function AdminOrdersPage() {
  const [orders, setOrders] = useState<any[]>([]);
  const [loading, setLoading] = useState(true);
  const [search, setSearch] = useState('');
  const [statusFilter, setStatusFilter] = useState('all');
  const [selected, setSelected] = useState<Order | null>(null);
  const [selectedDispute, setSelectedDispute] = useState<DeliveryDispute | null>(null);
  const [disputeLoading, setDisputeLoading] = useState(false);
  const [resolvingDispute, setResolvingDispute] = useState(false);
  const [receiptOrder, setReceiptOrder] = useState<Order | null>(null);
  const [summary, setSummary] = useState<any>({});

  const loadOrders = useCallback(async () => {
    setLoading(true);
    try {
      const params: any = { page: 1, pageSize: 100 };
      if (statusFilter !== 'all') params.status = statusFilter;
      if (search) params.search = search;
      const res = await adminOrdersApi.list(params);
      setOrders(res.data ?? []);
      if (res.summary) setSummary(res.summary);
    } catch {
      toast.error('Failed to load orders');
    } finally {
      setLoading(false);
    }
  }, [statusFilter, search]);

  useEffect(() => { loadOrders(); }, [loadOrders]);

  // Deep link from notifications: /admin/orders?order=<id>. Fetched on its own, since the
  // order may not be in the current tab or first page of the list.
  const [searchParams, setSearchParams] = useSearchParams();
  const linkedOrderId = searchParams.get('order');
  useEffect(() => {
    if (!linkedOrderId) return;
    adminOrdersApi.get(linkedOrderId)
      .then((o) => { if (o) setSelected(mapToOrder(o)); })
      .catch(() => toast.error('That order could not be found'));
    // mapToOrder is a plain mapping recreated each render
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [linkedOrderId]);

  useEffect(() => {
    let current = true;
    setSelectedDispute(null);
    if (!selected || selected.status !== 'disputed') {
      setDisputeLoading(false);
      return () => { current = false; };
    }
    setDisputeLoading(true);
    adminOrdersApi.getDispute(selected.id)
      .then((dispute) => { if (current) setSelectedDispute(dispute); })
      .catch(() => { if (current) toast.error('Could not load the delivery dispute'); })
      .finally(() => { if (current) setDisputeLoading(false); });
    return () => { current = false; };
    // The selected order only changes when the detail view opens another order.
    // Keep its dispute visible after the resolution changes the order status.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [selected?.id]);

  const closeDetail = () => {
    setSelected(null);
    if (searchParams.has('order')) {
      searchParams.delete('order');
      setSearchParams(searchParams, { replace: true });
    }
  };

  const filtered = orders;

  const updateStatus = async (id: string, status: OrderStatus) => {
    try {
      await adminOrdersApi.updateStatus(id, status);
      setOrders((prev) => prev.map((o) => o.id === id ? { ...o, status } : o));
      toast.success(`Order status updated to ${status}`);
      if (selected?.id === id) setSelected((prev) => prev ? { ...prev, status } : null);
    } catch {
      toast.error('Failed to update order status');
    }
  };

  const resolveDispute = async (
    resolution: 'release_supplier' | 'refund_shop' | 'confirm_refund',
    note?: string,
  ) => {
    if (!selected) return;
    setResolvingDispute(true);
    try {
      const result = await adminOrdersApi.resolveDispute(selected.id, resolution, note);
      setOrders((prev) => prev.map((o) => o.id === selected.id ? { ...o, status: result.status } : o));
      setSelected((prev) => prev ? { ...prev, status: result.status as OrderStatus } : null);
      setSelectedDispute((prev) => prev ? {
        ...prev,
        status: result.disputeStatus,
        resolution: resolution === 'confirm_refund' ? prev.resolution : resolution,
        resolutionNote: note ?? prev.resolutionNote,
        refundStatus: result.refundStatus ?? prev.refundStatus,
      } : prev);
      toast.success(
        result.disputeStatus === 'refund_pending_manual'
          ? 'Dispute held open until the manual refund is confirmed'
          : result.disputeStatus === 'refund_pending'
            ? 'Paystack refund requested; the dispute remains visible while it processes'
            : 'Dispute resolved',
      );
      void loadOrders();
    } catch {
      toast.error('Could not resolve this dispute');
      try {
        const dispute = await adminOrdersApi.getDispute(selected.id);
        setSelectedDispute(dispute);
      } catch {
        toast.error('Could not refresh the dispute status');
      }
    } finally {
      setResolvingDispute(false);
    }
  };

  const totalRevenue   = summary.deliveredRevenue ?? orders.filter((o) => o.status === 'delivered').reduce((s: number, o: any) => s + (o.totalAmount ?? 0), 0);
  const platformFees   = summary.totalPlatformFees ?? orders.reduce((s: number, o: any) => s + (o.platformCommission ?? 0), 0);
  const pendingCount   = summary.pendingCount ?? orders.filter((o) => o.status === 'pending').length;

  // Map API data to the shared Order shape without dropping group-buy economics or delivery metadata.
  const mapToOrder = (o: any): Order => {
    const items = (o.items ?? []).map((i: any) => {
      const quantity = Number(i.quantity ?? 0);
      const unitPrice = Number(i.unitPrice ?? i.price ?? 0);
      const originalUnitPrice = Number(i.originalUnitPrice ?? unitPrice);
      const discountAmount = Number(i.discountAmount ?? Math.max(0, originalUnitPrice - unitPrice));
      const discountPct = Number(i.discountPct ?? (originalUnitPrice > 0 ? discountAmount / originalUnitPrice * 100 : 0));
      return {
        productId: i.productId,
        productName: i.productName ?? i.name ?? '',
        productImage: i.productImage ?? '',
        quantity,
        price: unitPrice,
        originalUnitPrice,
        unitPrice,
        discountPct,
        discountAmount,
        originalLineTotal: Number(i.originalLineTotal ?? originalUnitPrice * quantity),
        discountLineAmount: Number(i.discountLineAmount ?? discountAmount * quantity),
        lineTotal: Number(i.lineTotal ?? unitPrice * quantity),
      };
    });
    const originalSubtotal = Number(o.originalSubtotal ?? items.reduce((sum: number, item: Order['items'][number]) => sum + Number(item.originalLineTotal ?? 0), 0));
    const subtotal = Number(o.subtotal ?? items.reduce((sum: number, item: Order['items'][number]) => sum + Number(item.lineTotal ?? 0), 0));

    return {
      id: o.id,
      orderNumber: o.orderNumber,
      shopId: o.shop?.id ?? o.shopId ?? '',
      shopName: o.shop?.shopName ?? o.shopName ?? '',
      shopAddress: o.shop?.address ?? o.shopAddress ?? '',
      items,
      originalSubtotal,
      totalDiscount: Number(o.totalDiscount ?? Math.max(0, originalSubtotal - subtotal)),
      subtotal,
      deliveryFee: Number(o.deliveryFee ?? 0),
      platformCommission: Number(o.platformCommission ?? 0),
      total: Number(o.totalAmount ?? o.total ?? 0),
      status: o.status,
      deliveryOption: o.deliveryType ?? 'standard',
      paymentMethod: o.paymentMethod ?? 'eft',
      paymentStatus: o.paymentStatus ?? 'pending',
      createdAt: o.createdAt,
      estimatedDelivery: o.estimatedDelivery,
      groupBuyId: o.groupBuyId ?? undefined,
      isGroupBuy: o.isGroupBuy ?? Boolean(o.groupBuyId),
      deliveryDistanceKm: o.deliveryDistanceKm == null ? undefined : Number(o.deliveryDistanceKm),
      deliveryLatitude: o.deliveryLatitude == null ? undefined : Number(o.deliveryLatitude),
      deliveryLongitude: o.deliveryLongitude == null ? undefined : Number(o.deliveryLongitude),
      shipsFrom: o.shipsFrom ?? undefined,
      driverName: o.driverName ?? null,
    };
  };

  return (
    <div className="p-4 sm:p-6 space-y-5 animate-in">
      <div className="flex items-center justify-between">
        <div>
          <h1 className="page-title">Orders</h1>
          <p className="page-subtitle">All platform orders across all suppliers and spaza shops</p>
        </div>
      </div>

      {/* Summary */}
      <div className="grid grid-cols-2 xl:grid-cols-4 gap-3 sm:gap-4">
        <div className="card p-3 sm:p-4 flex items-center gap-3">
          <div className="w-10 h-10 bg-blue-50 rounded-xl flex items-center justify-center flex-shrink-0"><ShoppingCart size={18} className="text-blue-600" /></div>
          <div><p className="text-2xl font-black tabular-nums">{summary.totalOrders ?? orders.length}</p><p className="text-xs text-gray-500 font-semibold">Total Orders</p></div>
        </div>
        <div className="card p-3 sm:p-4 flex items-center gap-3">
          <div className="w-10 h-10 bg-amber-50 rounded-xl flex items-center justify-center flex-shrink-0"><Clock size={18} className="text-amber-600" /></div>
          <div><p className="text-2xl font-black tabular-nums">{pendingCount}</p><p className="text-xs text-gray-500 font-semibold">Pending</p></div>
        </div>
        <div className="card p-3 sm:p-4 flex items-center gap-3">
          <div className="w-10 h-10 bg-emerald-50 rounded-xl flex items-center justify-center flex-shrink-0"><DollarSign size={18} className="text-emerald-600" /></div>
          <div><p className="text-2xl font-black tabular-nums">R{(Number(totalRevenue) / 1000).toFixed(1)}k</p><p className="text-xs text-gray-500 font-semibold">GMV Delivered</p></div>
        </div>
        <div className="card p-3 sm:p-4 flex items-center gap-3">
          <div className="w-10 h-10 bg-violet-50 rounded-xl flex items-center justify-center flex-shrink-0"><DollarSign size={18} className="text-violet-600" /></div>
          <div><p className="text-2xl font-black tabular-nums">R{Number(platformFees).toFixed(0)}</p><p className="text-xs text-gray-500 font-semibold">Platform Fees</p></div>
        </div>
      </div>

      {/* Status Tabs */}
      <div className="flex items-center gap-0.5 border-b border-gray-200 overflow-x-auto">
        {statusTabs.map(({ value, label }) => {
          const count = value === 'all'
            ? (summary.totalOrders ?? orders.length)
            : value === 'disputed'
              ? (summary.disputedCount ?? orders.filter((o) => o.status === value).length)
              : orders.filter((o) => o.status === value).length;
          return (
            <button key={value} onClick={() => setStatusFilter(value)}
              className={clsx('flex items-center gap-1.5 px-4 py-3 text-sm font-semibold border-b-2 transition-all whitespace-nowrap',
                statusFilter === value ? 'border-brand-blue text-brand-blue' : 'border-transparent text-gray-500 hover:text-gray-700 hover:border-gray-300'
              )}>
              {label}
              {count > 0 && (
                <span className={clsx('text-[10px] font-black px-1.5 py-0.5 rounded-full min-w-[18px] text-center',
                  statusFilter === value ? 'bg-brand-blue text-white' : 'bg-white border border-brand-blue-light text-ink-2'
                )}>{count}</span>
              )}
            </button>
          );
        })}
      </div>

      {/* Search */}
      <div className="relative max-w-sm">
        <Search size={14} className="absolute left-3.5 top-3 text-gray-400" />
        <input value={search} onChange={(e) => setSearch(e.target.value)} className="input pl-10" placeholder="Search order # or shop name..." />
      </div>

      {/* Table */}
      <div className="card overflow-x-auto">
        {loading ? (
          <div className="p-16 text-center">
            <Loader2 size={36} className="text-gray-300 mx-auto mb-3 animate-spin" />
            <p className="font-bold text-gray-500">Loading orders...</p>
          </div>
        ) : filtered.length === 0 ? (
          <div className="p-16 text-center">
            <ShoppingCart size={36} className="text-gray-200 mx-auto mb-3" />
            <p className="font-bold text-gray-600">No orders found</p>
          </div>
        ) : (
          <table className="w-full text-sm">
            <thead>
              <tr className="border-b border-gray-100 bg-gray-50/60">
                <th className="table-header">Order #</th>
                <th className="table-header">Shop</th>
                <th className="table-header">Supplier</th>
                <th className="table-header text-right">Total</th>
                <th className="table-header text-right">Platform Fee</th>
                <th className="table-header text-center">Status</th>
                <th className="table-header text-center">Payment</th>
                <th className="table-header">Date</th>
                <th className="table-header text-center">Actions</th>
              </tr>
            </thead>
            <tbody>
              {filtered.map((order: any) => (
                <tr key={order.id} className="table-row">
                  <td className="table-cell">
                    <button onClick={() => setSelected(mapToOrder(order))} className="font-bold text-blue-600 hover:underline whitespace-nowrap" title={order.orderNumber}>{shortOrderNumber(order.orderNumber)}</button>
                  </td>
                  <td className="table-cell">
                    <p className="font-semibold text-gray-900">{order.shopName}</p>
                    <p className="text-xs text-gray-400">{order.shopAddress}</p>
                  </td>
                  <td className="table-cell text-xs text-gray-500 font-semibold">
                    {order.supplierName ?? '—'}
                  </td>
                  <td className="table-cell text-right font-black tabular-nums">R{Number(order.totalAmount ?? 0).toLocaleString()}</td>
                  <td className="table-cell text-right font-semibold text-violet-700 tabular-nums">R{Number(order.platformCommission ?? 0).toFixed(2)}</td>
                  <td className="table-cell text-center"><OrderStatusBadge status={order.status} /></td>
                  <td className="table-cell text-center"><PaymentStatusBadge status={order.paymentStatus ?? 'pending'} /></td>
                  <td className="table-cell text-xs text-gray-400">
                    {order.createdAt && <>
                      <p>{format(new Date(order.createdAt), 'dd MMM yyyy')}</p>
                      <p>{format(new Date(order.createdAt), 'HH:mm')}</p>
                    </>}
                  </td>
                  <td className="table-cell">
                    <div className="flex items-center justify-center gap-1">
                      <button onClick={() => setSelected(mapToOrder(order))} className="p-2 rounded-lg text-gray-400 hover:text-blue-600 hover:bg-blue-50 transition-all" title="View">
                        <Eye size={14} />
                      </button>
                      <button onClick={() => setReceiptOrder(mapToOrder(order))} className="p-2 rounded-lg text-gray-400 hover:text-green-600 hover:bg-green-50 transition-all" title="View Receipt">
                        <Receipt size={14} />
                      </button>
                      {(order.paymentStatus === 'refund_needed' || order.paymentStatus === 'refund_pending') && (
                        <button
                          onClick={async () => {
                            const reference = window.prompt(`Refund R${Number(order.totalAmount ?? 0).toFixed(2)} to the shop in Paystack (or by EFT), then enter the refund reference:`);
                            if (!reference?.trim()) return;
                            try {
                              const res = await adminOrdersApi.refundDone(order.id, reference.trim());
                              toast.success(res.message ?? 'Refund recorded.');
                              loadOrders();
                            } catch (err: any) {
                              toast.error(err?.response?.data?.message ?? 'Could not record the refund');
                            }
                          }}
                          className="p-2 rounded-lg text-red-500 hover:text-red-700 hover:bg-red-50 transition-all" title="Record the refund"
                        >
                          <Undo2 size={14} />
                        </button>
                      )}
                      {['confirmed', 'processing', 'ready', 'dispatched', 'delivered'].includes(order.status) && (
                        <button onClick={() => invoicesApi.open(order.id).catch(() => undefined)} className="p-2 rounded-lg text-gray-400 hover:text-primary hover:bg-primary-50 transition-all" title="Tax invoice (PDF)">
                          <FileText size={14} />
                        </button>
                      )}
                      {order.status === 'pending' && (
                        <>
                          <button onClick={() => updateStatus(order.id, 'processing')} className="p-2 rounded-lg text-gray-400 hover:text-emerald-600 hover:bg-emerald-50 transition-all" title="Accept">
                            <CheckCircle size={14} />
                          </button>
                          <button onClick={() => updateStatus(order.id, 'cancelled')} className="p-2 rounded-lg text-gray-400 hover:text-red-500 hover:bg-red-50 transition-all" title="Cancel">
                            <XCircle size={14} />
                          </button>
                        </>
                      )}
                      {order.status === 'processing' && (
                        <button onClick={() => updateStatus(order.id, 'dispatched')} className="p-2 rounded-lg text-gray-400 hover:text-indigo-600 hover:bg-indigo-50 transition-all" title="Mark Dispatched">
                          <Truck size={14} />
                        </button>
                      )}
                      {order.status === 'dispatched' && (
                        <button onClick={() => updateStatus(order.id, 'delivered')} className="p-2 rounded-lg text-gray-400 hover:text-emerald-600 hover:bg-emerald-50 transition-all" title="Mark Delivered">
                          <CheckCircle size={14} />
                        </button>
                      )}
                    </div>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </div>

      {selected && (
        <OrderDetailModal
          key={selected.id}
          order={selected}
          onClose={closeDetail}
          onUpdateStatus={updateStatus}
          dispute={selectedDispute}
          disputeLoading={disputeLoading}
          resolvingDispute={resolvingDispute}
          onResolveDispute={resolveDispute}
        />
      )}
      {receiptOrder && <OrderReceiptModal order={receiptOrder} onClose={() => setReceiptOrder(null)} />}
    </div>
  );
}
