import { useState } from 'react';
import { Link } from 'react-router-dom';
import { useForm } from 'react-hook-form';
import { zodResolver } from '@hookform/resolvers/zod';
import { z } from 'zod';
import toast from 'react-hot-toast';
import { Eye, EyeOff, CheckCircle, ArrowRight, Building2, User, Lock, MailCheck } from 'lucide-react';
import { Spinner } from '../../components/ui';
import AddressAutocomplete from '../../components/ui/AddressAutocomplete';
import { authApi } from '../../services/api';

const schema = z.object({
  companyName: z.string().min(2, 'Required'),
  registrationNumber: z.string().min(5, 'Required'),
  contactName: z.string().min(2, 'Required'),
  email: z.string().email('Invalid email'),
  phone: z.string().min(10, 'Invalid phone number'),
  address: z.string().min(5, 'Required'),
  city: z.string().optional(),
  province: z.string().optional(),
  postalCode: z.string().optional(),
  latitude: z.number({ required_error: 'Pick the address from the suggestions', invalid_type_error: 'Pick the address from the suggestions' }),
  longitude: z.number({ required_error: 'Pick the address from the suggestions', invalid_type_error: 'Pick the address from the suggestions' }),
  password: z.string().min(8, 'Minimum 8 characters'),
  confirmPassword: z.string(),
}).refine((d) => d.password === d.confirmPassword, {
  message: 'Passwords do not match',
  path: ['confirmPassword'],
});
type FormData = z.infer<typeof schema>;

const steps = [
  { label: 'Company', icon: Building2 },
  { label: 'Contact', icon: User },
  { label: 'Security', icon: Lock },
];

export default function RegisterPage() {
  const [loading, setLoading] = useState(false);
  const [showPw, setShowPw] = useState(false);
  const [step, setStep] = useState(0);
  const [acceptedPrivacy, setAcceptedPrivacy] = useState(false);
  // Signing up is a request to join: an admin approves it before the supplier can sign in
  const [requestSent, setRequestSent] = useState<string | null>(null);

  const { register, handleSubmit, trigger, setValue, watch, formState: { errors } } = useForm<FormData>({
    resolver: zodResolver(schema),
  });
  const addressText = watch('address') ?? '';
  const addressConfirmed = watch('latitude') != null;

  const stepFields: (keyof FormData)[][] = [
    ['companyName', 'registrationNumber', 'address', 'latitude'],
    ['contactName', 'email', 'phone'],
    ['password', 'confirmPassword'],
  ];

  const nextStep = async () => {
    const valid = await trigger(stepFields[step]);
    if (valid) setStep((s) => Math.min(s + 1, 2));
  };

  const onSubmit = async (data: FormData) => {
    if (!acceptedPrivacy) { toast.error('Please read and accept the privacy notice to send your request.'); return; }
    setLoading(true);
    try {
      const res = await authApi.register({
        role: 'supplier',
        email: data.email,
        phone: data.phone,
        password: data.password,
        companyName: data.companyName,
        contactPerson: data.contactName,
        address: data.address,
        city: data.city,
        province: data.province,
        postalCode: data.postalCode,
        latitude: data.latitude,
        longitude: data.longitude,
        acceptedPrivacyNotice: acceptedPrivacy,
      });

      if (!res.success) {
        toast.error(res.message || 'Your request could not be sent');
        return;
      }
      setRequestSent(data.email);
    } catch (err: unknown) {
      const msg = (err as { response?: { data?: { message?: string } } })?.response?.data?.message;
      toast.error(msg || 'Your request could not be sent. Please try again.');
    } finally {
      setLoading(false);
    }
  };

  return (
    <div className="min-h-screen flex bg-[#0A1A0F] overflow-hidden">
      {/* Left Panel */}
      <div className="hidden lg:flex lg:w-[42%] relative flex-col overflow-hidden">
        <div className="absolute inset-0 bg-gradient-to-br from-[#0A1A0F] via-[#1B4332] to-[#0D2E1A]" />
        <div className="absolute top-[-100px] left-[-60px] w-[400px] h-[400px] rounded-full bg-[#4CAF50]/10 blur-[80px]" />
        <div className="absolute bottom-[-80px] right-[-40px] w-[350px] h-[350px] rounded-full bg-[#F59E0B]/8 blur-[70px]" />
        <div className="absolute inset-0 opacity-[0.04]" style={{ backgroundImage: `linear-gradient(rgba(255,255,255,0.5) 1px, transparent 1px), linear-gradient(90deg, rgba(255,255,255,0.5) 1px, transparent 1px)`, backgroundSize: '40px 40px' }} />

        <div className="relative z-10 flex flex-col h-full p-12">
          <div className="flex items-center gap-3.5 mb-12">
            <img src="/spazasure_logo.png" alt="SpazaSure" className="w-12 h-12 object-contain flex-shrink-0" />
            <div>
              <h1 className="text-xl font-black text-white tracking-tight leading-none">SPAZASURE</h1>
              <p className="text-[10px] font-bold tracking-[0.2em] uppercase text-[#4CAF50] mt-0.5">Supplier Portal</p>
            </div>
          </div>

          <div className="inline-flex items-center gap-2 bg-[#4CAF50]/15 border border-[#4CAF50]/25 rounded-full px-3.5 py-1.5 mb-5 w-fit">
            <span className="w-1.5 h-1.5 rounded-full bg-[#4CAF50] animate-pulse" />
            <span className="text-[11px] font-bold text-[#4CAF50] tracking-wide uppercase">Suppliers join by approval</span>
          </div>

          <h2 className="text-4xl font-black text-white leading-[1.1] tracking-tight mb-4">
            Join South Africa's<br />
            <span className="text-transparent bg-clip-text bg-gradient-to-r from-[#4CAF50] to-[#81C784]">fastest growing</span><br />
            spaza marketplace
          </h2>
          <p className="text-[#A7C4B0] text-sm leading-relaxed mb-8 max-w-sm">
            Request to join as a supplier. Our team reviews every request before an account is opened.
          </p>

          <div className="space-y-3 mb-8">
            {['Free to join, no upfront cost', 'Every request reviewed within 2 business days', 'Sign in and start selling once approved', 'Dedicated onboarding support'].map((item) => (
              <div key={item} className="flex items-center gap-3">
                <div className="w-5 h-5 rounded-full bg-[#4CAF50]/20 flex items-center justify-center flex-shrink-0">
                  <CheckCircle size={11} className="text-[#4CAF50]" />
                </div>
                <p className="text-[#C8DDD0] text-sm">{item}</p>
              </div>
            ))}
          </div>

          <div className="mt-auto bg-white/[0.04] border border-white/[0.07] rounded-2xl p-5">
            <p className="text-[#7A9E8A] text-xs font-bold uppercase tracking-wide mb-3">Required documents once you're approved</p>
            <div className="space-y-2">
              {['CIPC Certificate', 'Tax Clearance Certificate', 'BEE Certificate'].map((doc) => (
                <div key={doc} className="flex items-center gap-2.5">
                  <div className="w-1.5 h-1.5 rounded-full bg-[#4CAF50]" />
                  <p className="text-white text-xs font-medium">{doc}</p>
                </div>
              ))}
            </div>
          </div>
        </div>
      </div>

      {/* Right Form */}
      <div className="flex-1 flex items-center justify-center p-6 lg:p-10 bg-[#F4F7F5] overflow-y-auto">
        <div className="w-full max-w-lg animate-slide-up">
          <div className="lg:hidden flex items-center gap-3 mb-8">
            <img src="/spazasure_logo.png" alt="SpazaSure" className="w-10 h-10 object-contain flex-shrink-0" />
            <div>
              <h1 className="text-lg font-black text-[#1B4332] leading-none">SPAZASURE</h1>
              <p className="text-[10px] font-bold tracking-widest uppercase text-[#4CAF50]">Supplier Portal</p>
            </div>
          </div>

          <div className="bg-white rounded-3xl shadow-[0_8px_40px_rgba(0,0,0,0.10)] border border-gray-100/80 p-8">
            {requestSent ? (
              <div className="text-center py-6">
                <div className="w-14 h-14 rounded-full bg-emerald-50 flex items-center justify-center mx-auto mb-5">
                  <MailCheck size={26} className="text-emerald-600" />
                </div>
                <h2 className="text-2xl font-black text-gray-900 tracking-tight mb-2">Request sent</h2>
                <p className="text-gray-500 text-sm leading-relaxed max-w-sm mx-auto">
                  Thanks for asking to join SpazaSure. Our team will review your request and email{' '}
                  <span className="font-semibold text-gray-700">{requestSent}</span> once you can sign in,
                  usually within 2 business days.
                </p>
                <Link to="/login" className="btn-secondary inline-flex mt-7">Back to sign in</Link>
              </div>
            ) : (
            <>
            <div className="mb-7">
              <h2 className="text-2xl font-black text-gray-900 tracking-tight">Request to join as a supplier</h2>
              <p className="text-gray-400 text-sm mt-1 font-medium">We review every request. You can sign in once it's approved.</p>
            </div>

            {/* Step Indicator */}
            <div className="flex items-center gap-2 mb-8">
              {steps.map(({ label, icon: Icon }, i) => (
                <div key={label} className="flex items-center gap-2 flex-1">
                  <div className={`flex items-center gap-1.5 px-3 py-1.5 rounded-full text-xs font-bold transition-all ${
                    i === step ? 'bg-primary text-white' :
                    i < step ? 'bg-emerald-100 text-emerald-700' :
                    'bg-gray-100 text-gray-400'
                  }`}>
                    {i < step ? <CheckCircle size={12} /> : <Icon size={12} />}
                    {label}
                  </div>
                  {i < 2 && <div className={`flex-1 h-0.5 rounded-full ${i < step ? 'bg-emerald-300' : 'bg-gray-200'}`} />}
                </div>
              ))}
            </div>

            <form onSubmit={handleSubmit(onSubmit)}>
              {step === 0 && (
                <div className="space-y-4 animate-slide-up">
                  <div>
                    <label className="label">Company Name</label>
                    <input {...register('companyName')} className={`input ${errors.companyName ? 'input-error' : ''}`} placeholder="Fresh Foods SA (Pty) Ltd" />
                    {errors.companyName && <p className="text-red-500 text-xs mt-1.5 font-medium">{errors.companyName.message}</p>}
                  </div>
                  <div>
                    <label className="label">CIPC Registration Number</label>
                    <input {...register('registrationNumber')} className={`input ${errors.registrationNumber ? 'input-error' : ''}`} placeholder="2020/123456/07" />
                    {errors.registrationNumber && <p className="text-red-500 text-xs mt-1.5 font-medium">{errors.registrationNumber.message}</p>}
                  </div>
                  <div>
                    <label className="label">Business Address</label>
                    <AddressAutocomplete
                      value={addressText}
                      confirmed={addressConfirmed}
                      error={errors.address?.message ?? errors.latitude?.message}
                      placeholder="12 Industrial Road, Johannesburg"
                      onTextChange={(text) => {
                        setValue('address', text, { shouldValidate: false });
                        setValue('latitude', undefined as unknown as number);
                        setValue('longitude', undefined as unknown as number);
                      }}
                      onSelect={(s) => {
                        setValue('address', s.label, { shouldValidate: true });
                        setValue('city', s.city);
                        setValue('province', s.province);
                        setValue('postalCode', s.postalCode);
                        setValue('latitude', s.latitude, { shouldValidate: true });
                        setValue('longitude', s.longitude);
                      }}
                    />
                  </div>
                </div>
              )}

              {step === 1 && (
                <div className="space-y-4 animate-slide-up">
                  <div>
                    <label className="label">Contact Person</label>
                    <input {...register('contactName')} className={`input ${errors.contactName ? 'input-error' : ''}`} placeholder="Full name" />
                    {errors.contactName && <p className="text-red-500 text-xs mt-1.5 font-medium">{errors.contactName.message}</p>}
                  </div>
                  <div>
                    <label className="label">Business Email</label>
                    <input {...register('email')} type="email" className={`input ${errors.email ? 'input-error' : ''}`} placeholder="you@company.co.za" />
                    {errors.email && <p className="text-red-500 text-xs mt-1.5 font-medium">{errors.email.message}</p>}
                  </div>
                  <div>
                    <label className="label">Phone Number</label>
                    <input {...register('phone')} className={`input ${errors.phone ? 'input-error' : ''}`} placeholder="+27 82 000 0000" />
                    {errors.phone && <p className="text-red-500 text-xs mt-1.5 font-medium">{errors.phone.message}</p>}
                  </div>
                </div>
              )}

              {step === 2 && (
                <div className="space-y-4 animate-slide-up">
                  <div>
                    <label className="label">Password</label>
                    <div className="relative">
                      <input {...register('password')} type={showPw ? 'text' : 'password'} className={`input pr-11 ${errors.password ? 'input-error' : ''}`} placeholder="Min 8 characters" />
                      <button type="button" onClick={() => setShowPw(!showPw)} className="absolute right-3.5 top-2.5 text-gray-400 hover:text-gray-600">
                        {showPw ? <EyeOff size={16} /> : <Eye size={16} />}
                      </button>
                    </div>
                    {errors.password && <p className="text-red-500 text-xs mt-1.5 font-medium">{errors.password.message}</p>}
                  </div>
                  <div>
                    <label className="label">Confirm Password</label>
                    <input {...register('confirmPassword')} type="password" className={`input ${errors.confirmPassword ? 'input-error' : ''}`} placeholder="••••••••" />
                    {errors.confirmPassword && <p className="text-red-500 text-xs mt-1.5 font-medium">{errors.confirmPassword.message}</p>}
                  </div>
                  <label className="flex items-start gap-2.5 text-xs text-gray-600 bg-gray-50 rounded-xl p-3 border border-gray-100 cursor-pointer">
                    <input type="checkbox" checked={acceptedPrivacy} onChange={(e) => setAcceptedPrivacy(e.target.checked)} className="mt-0.5" />
                    <span>
                      I have read the{' '}
                      <a href="/privacy" target="_blank" rel="noreferrer" className="font-semibold text-primary underline">SpazaSure privacy notice</a>{' '}
                      and agree that SpazaSure may process my and my company's information as it describes, including identity and
                      business checks by its verification partner, Didit, which takes place outside South Africa.
                    </span>
                  </label>
                </div>
              )}

              <div className="flex gap-3 mt-7">
                {step > 0 && (
                  <button type="button" onClick={() => setStep((s) => s - 1)} className="btn-secondary flex-1">
                    Back
                  </button>
                )}
                {step < 2 ? (
                  <button type="button" onClick={nextStep} className="btn-primary flex-1 flex items-center justify-center gap-2">
                    Continue <ArrowRight size={15} />
                  </button>
                ) : (
                  <button type="submit" disabled={loading || !acceptedPrivacy} className="btn-primary flex-1 flex items-center justify-center gap-2">
                    {loading ? <Spinner size="sm" /> : <CheckCircle size={15} />}
                    {loading ? 'Sending request...' : 'Send request'}
                  </button>
                )}
              </div>
            </form>

            <p className="text-center text-sm text-gray-500 mt-6">
              Already have an account?{' '}
              <Link to="/login" className="text-primary font-bold hover:underline">Sign in</Link>
            </p>
            </>
            )}
          </div>
        </div>
      </div>
    </div>
  );
}
