import React, { useState } from 'react';
import { Heart, ArrowRight, Sparkles, Moon, PartyPopper, Image as ImageIcon, Key, User, Lock, UserPlus, LogIn } from 'lucide-react';
import { Couple } from '../types';

interface LandingScreenProps {
  couple: Couple;
  setCouple: (couple: Couple) => void;
  daysTogether: number;
  onEnterApp: () => void;
  onLoginSuccess: (username: string, coupleData: Couple) => void;
  onEnterDemoMode: () => void;
}

export default function LandingScreen({ couple, setCouple, daysTogether, onEnterApp, onLoginSuccess, onEnterDemoMode }: LandingScreenProps) {
  const [partnerIdInput, setPartnerIdInput] = useState('');
  const [isConnecting, setIsConnecting] = useState(false);
  const [errorMessage, setErrorMessage] = useState('');
  const [successMessage, setSuccessMessage] = useState('');
  const [showConfig, setShowConfig] = useState(false);

  // Custom configuration inputs
  const [name1, setName1] = useState(couple.name1);
  const [name2, setName2] = useState(couple.name2);
  const [startDate, setStartDate] = useState(couple.startDate);

  // Auth States
  const [authMode, setAuthMode] = useState<'connect' | 'login' | 'register'>('connect');
  const [authUsername, setAuthUsername] = useState('');
  const [authPassword, setAuthPassword] = useState('');
  const [regUsername, setRegUsername] = useState('');
  const [regPassword, setRegPassword] = useState('');
  const [regName1, setRegName1] = useState('');
  const [regName2, setRegName2] = useState('');
  const [regStartDate, setRegStartDate] = useState('2023-02-15');

  const getRegisteredUsers = () => {
    try {
      const saved = localStorage.getItem('aura_registered_users');
      return saved ? JSON.parse(saved) : {};
    } catch (e) {
      return {};
    }
  };

  const saveRegisteredUsers = (users: any) => {
    localStorage.setItem('aura_registered_users', JSON.stringify(users));
  };

  const handleConnect = (e: React.FormEvent) => {
    e.preventDefault();
    if (!partnerIdInput.trim()) {
      setErrorMessage('Vui lòng nhập ID kết nối!');
      return;
    }

    setIsConnecting(true);
    setErrorMessage('');
    setSuccessMessage('');

    // Simulate real connection checking
    setTimeout(() => {
      setIsConnecting(false);
      setCouple({
        ...couple,
        name1,
        name2,
        startDate,
        isConnected: true
      });
    }, 1200);
  };

  const handleLogin = (e: React.FormEvent) => {
    e.preventDefault();
    if (!authUsername.trim() || !authPassword.trim()) {
      setErrorMessage('Vui lòng nhập đầy đủ tên tài khoản và mật khẩu!');
      return;
    }

    const users = getRegisteredUsers();
    const user = users[authUsername.trim().toLowerCase()];

    if (!user || user.password !== authPassword) {
      setErrorMessage('Tên tài khoản hoặc mật khẩu không chính xác!');
      return;
    }

    setErrorMessage('');
    setSuccessMessage('Đăng nhập thành công!');

    setTimeout(() => {
      const userCouple: Couple = user.couple || {
        name1: user.name1 || 'Minh',
        name2: user.name2 || 'Thảo',
        startDate: user.startDate || '2023-02-15',
        avatar1: 'https://images.unsplash.com/photo-1534528741775-53994a69daeb?q=80&w=200&auto=format&fit=cover',
        avatar2: 'https://images.unsplash.com/photo-1507003211169-0a1dd7228f2d?q=80&w=200&auto=format&fit=cover',
        id1: 'AURA-8829',
        id2: 'AURA-1234',
        isConnected: true,
      };
      onLoginSuccess(authUsername.trim().toLowerCase(), userCouple);
    }, 800);
  };

  const handleRegister = (e: React.FormEvent) => {
    e.preventDefault();
    if (!regUsername.trim() || !regPassword.trim() || !regName1.trim() || !regName2.trim()) {
      setErrorMessage('Vui lòng nhập đầy đủ thông tin đăng ký!');
      return;
    }

    const users = getRegisteredUsers();
    const normalizedUsername = regUsername.trim().toLowerCase();

    if (users[normalizedUsername]) {
      setErrorMessage('Tên tài khoản đã tồn tại, vui lòng chọn tên khác!');
      return;
    }

    const newCouple: Couple = {
      name1: regName1.trim(),
      name2: regName2.trim(),
      startDate: regStartDate,
      avatar1: 'https://images.unsplash.com/photo-1534528741775-53994a69daeb?q=80&w=200&auto=format&fit=cover',
      avatar2: 'https://images.unsplash.com/photo-1507003211169-0a1dd7228f2d?q=80&w=200&auto=format&fit=cover',
      id1: 'AURA-' + Math.floor(1000 + Math.random() * 9000),
      id2: 'AURA-' + Math.floor(1000 + Math.random() * 9000),
      isConnected: true,
    };

    users[normalizedUsername] = {
      username: normalizedUsername,
      password: regPassword,
      couple: newCouple,
    };

    saveRegisteredUsers(users);
    setErrorMessage('');
    setSuccessMessage('Đăng ký thành công! Đang tự động đăng nhập...');

    setTimeout(() => {
      onLoginSuccess(normalizedUsername, newCouple);
    }, 1000);
  };

  const handleUpdateNamesAndStart = () => {
    setCouple({
      ...couple,
      name1,
      name2,
      startDate,
    });
    setShowConfig(false);
  };

  return (
    <div className="relative w-full min-h-screen flex flex-col justify-between select-none">
      {/* Background Image Layer with smooth parallax scale effect */}
      <div className="absolute inset-0 z-0 overflow-hidden">
        <div
          className="w-full h-full bg-cover bg-center opacity-65 scale-105 transition-all duration-1000"
          style={{
            backgroundImage: "url('https://lh3.googleusercontent.com/aida-public/AB6AXuBqR8-75l8a04j24pGbOB0jgEMfkKrBavH7kK6TF-nxp4TxxOePHOLN3n3fOkdb36FAW6fMRVy23CbSi8n2TrTRD9c9agTLAXmtdvYegs_HLzzfwxQcg8KSHjlgX9_ZWLaa62CLfzVcbCcNzY7TTdVg4aUINYXzK8tcMitL-zHSiIVyQO8EmcMz6NHSDxA91Ui9cfNfntHSCyPgR6_ZcZfzhmGcIrSUC2p9wkbjSvjAs07IljfUAJwLtUVEKgM8pwle7Oi_kk82jB3H')"
          }}
        />
        <div className="absolute inset-0 bg-gradient-to-b from-background/40 via-background/80 to-background" />
      </div>

      {/* Header / Navigation Bar */}
      <nav className="relative z-20 w-full px-6 md:px-12 py-6 flex justify-between items-center bg-transparent">
        <div className="flex items-center gap-2">
          <Heart className="w-8 h-8 text-primary fill-primary/30 heart-pulse" />
          <span className="font-headline text-2xl font-bold text-primary tracking-tight">Aura of Intimacy</span>
        </div>
        <div className="hidden md:flex gap-8 items-center">
          <button
            onClick={() => setShowConfig(!showConfig)}
            className="font-body text-sm font-semibold text-on-surface-variant hover:text-primary transition-colors cursor-pointer"
          >
            Thiết lập câu chuyện
          </button>
          <a href="#" className="font-body text-sm font-semibold text-on-surface-variant hover:text-primary transition-colors">Tính năng</a>
          <button
            onClick={onEnterApp}
            className="bg-primary text-on-primary px-6 py-2.5 rounded-full font-body text-sm font-bold shadow-md hover:bg-primary/95 hover:scale-[1.02] transition-all cursor-pointer"
          >
            Tham gia ngay
          </button>
        </div>
      </nav>

      {/* Main Content Area */}
      <main className="relative z-10 flex-grow flex flex-col items-center justify-center px-6 py-12 text-center max-w-4xl mx-auto">
        {/* Story Configuration Panel (Hidden by default, overlays nicely) */}
        {showConfig && (
          <div className="bg-white/95 backdrop-blur-md p-6 rounded-3xl border border-primary-container/60 shadow-xl max-w-md w-full mb-8 z-30 transition-all text-left">
            <h3 className="font-headline text-xl font-bold text-primary mb-4">Cấu hình hành trình của bạn</h3>
            <div className="space-y-4">
              <div>
                <label className="block text-xs font-semibold text-on-surface-variant mb-1">Tên của bạn</label>
                <input
                  type="text"
                  value={name1}
                  onChange={(e) => setName1(e.target.value)}
                  className="w-full bg-surface-container-low border border-outline-variant rounded-full px-4 py-2 focus:ring-2 focus:ring-primary/20 outline-none font-body text-sm text-on-surface"
                />
              </div>
              <div>
                <label className="block text-xs font-semibold text-on-surface-variant mb-1">Tên người ấy</label>
                <input
                  type="text"
                  value={name2}
                  onChange={(e) => setName2(e.target.value)}
                  className="w-full bg-surface-container-low border border-outline-variant rounded-full px-4 py-2 focus:ring-2 focus:ring-primary/20 outline-none font-body text-sm text-on-surface"
                />
              </div>
              <div>
                <label className="block text-xs font-semibold text-on-surface-variant mb-1">Ngày bắt đầu yêu</label>
                <input
                  type="date"
                  value={startDate}
                  onChange={(e) => setStartDate(e.target.value)}
                  className="w-full bg-surface-container-low border border-outline-variant rounded-full px-4 py-2 focus:ring-2 focus:ring-primary/20 outline-none font-body text-sm text-on-surface"
                />
              </div>
              <div className="flex gap-2 pt-2">
                <button
                  onClick={handleUpdateNamesAndStart}
                  className="flex-1 bg-primary text-on-primary py-2 px-4 rounded-full font-body text-xs font-bold hover:bg-primary/95 transition-all"
                >
                  Lưu thay đổi
                </button>
                <button
                  onClick={() => setShowConfig(false)}
                  className="flex-1 bg-surface-container text-on-surface-variant py-2 px-4 rounded-full font-body text-xs font-bold hover:bg-surface-container-high transition-all"
                >
                  Hủy
                </button>
              </div>
            </div>
          </div>
        )}

        {/* STATE 1: Not Connected */}
        {!couple.isConnected ? (
          <div className="w-full flex flex-col items-center">
            <div className="mb-6 opacity-80 animate-bounce" style={{ animationDuration: '3s' }}>
              <Heart className="w-14 h-14 text-tertiary fill-tertiary-container/40" />
            </div>

            <div className="bg-white/70 backdrop-blur-md p-8 md:p-10 rounded-3xl border border-tertiary/20 shadow-2xl relative max-w-xl w-full mb-6">
              <h1 className="font-headline text-2xl md:text-3xl text-primary font-bold mb-3 leading-tight text-center">
                Cùng nhau viết tiếp câu chuyện tình yêu...
              </h1>
              <p className="font-body text-xs md:text-sm text-on-surface-variant/90 mb-6 max-w-md mx-auto text-center">
                Kết nối với nửa kia qua Mã ghép đôi hoặc tạo Tài khoản riêng để bắt đầu lưu giữ kỷ niệm vĩnh viễn.
              </p>

              <div className="flex bg-surface-container rounded-full p-1 mb-6 border border-outline-variant/30 max-w-md mx-auto">
                <button
                  type="button"
                  onClick={() => { setAuthMode('connect'); setErrorMessage(''); setSuccessMessage(''); }}
                  className={`flex-1 py-2 px-3 rounded-full text-xs font-bold font-body transition-all cursor-pointer flex items-center justify-center gap-1.5 ${
                    authMode === 'connect' ? 'bg-primary text-on-primary shadow-sm' : 'text-on-surface-variant hover:text-primary'
                  }`}
                >
                  <Key className="w-3.5 h-3.5" /> Mã Ghép Đôi
                </button>
                <button
                  type="button"
                  onClick={() => { setAuthMode('login'); setErrorMessage(''); setSuccessMessage(''); }}
                  className={`flex-1 py-2 px-3 rounded-full text-xs font-bold font-body transition-all cursor-pointer flex items-center justify-center gap-1.5 ${
                    authMode === 'login' ? 'bg-primary text-on-primary shadow-sm' : 'text-on-surface-variant hover:text-primary'
                  }`}
                >
                  <LogIn className="w-3.5 h-3.5" /> Đăng Nhập
                </button>
                <button
                  type="button"
                  onClick={() => { setAuthMode('register'); setErrorMessage(''); setSuccessMessage(''); }}
                  className={`flex-1 py-2 px-3 rounded-full text-xs font-bold font-body transition-all cursor-pointer flex items-center justify-center gap-1.5 ${
                    authMode === 'register' ? 'bg-primary text-on-primary shadow-sm' : 'text-on-surface-variant hover:text-primary'
                  }`}
                >
                  <UserPlus className="w-3.5 h-3.5" /> Đăng Ký
                </button>
              </div>

              {authMode === 'connect' && (
                <form onSubmit={handleConnect} className="bg-surface-container-low p-5 rounded-2xl border border-outline-variant/30 text-left transition-all">
                  <label className="block font-body text-xs font-bold text-secondary mb-2.5">Nhập mã kết nối của hai bạn</label>
                  <div className="flex flex-col sm:flex-row gap-3">
                    <div className="relative flex-grow">
                      <Key className="absolute left-3.5 top-1/2 -translate-y-1/2 text-outline w-4 h-4" />
                      <input
                        type="text"
                        placeholder="Nhập ID của người ấy (Ví dụ: AURA-8829)"
                        value={partnerIdInput}
                        onChange={(e) => setPartnerIdInput(e.target.value)}
                        className="w-full bg-white border border-outline-variant rounded-full py-2.5 pl-10 pr-4 focus:ring-2 focus:ring-primary/20 focus:border-primary outline-none transition-all font-body text-xs"
                      />
                    </div>
                    <button
                      type="submit"
                      disabled={isConnecting}
                      className="bg-primary text-on-primary font-body text-xs font-bold py-2.5 px-6 rounded-full shadow-md hover:bg-primary/95 active:scale-95 transition-all whitespace-nowrap cursor-pointer flex items-center justify-center gap-1.5"
                    >
                      {isConnecting && <span className="animate-spin rounded-full h-3 w-3 border-2 border-white border-t-transparent" />}
                      {isConnecting ? 'Đang kết nối...' : 'Kết nối ngay'}
                    </button>
                  </div>

                  {errorMessage && <p className="mt-2 text-xs text-error font-medium">{errorMessage}</p>}
                  {successMessage && <p className="mt-2 text-xs text-primary font-medium">{successMessage}</p>}

                  <div className="mt-4 flex justify-between items-center text-xs font-medium text-on-surface-variant/75 pt-2 border-t border-outline-variant/10">
                    <p>ID của bạn: <span className="font-bold text-primary">AURA-8829</span></p>
                    <button
                      type="button"
                      onClick={() => { setPartnerIdInput('AURA-8829'); setErrorMessage(''); }}
                      className="text-primary hover:underline font-bold"
                    >
                      Sử dụng mã mẫu
                    </button>
                  </div>
                </form>
              )}

              {authMode === 'login' && (
                <form onSubmit={handleLogin} className="bg-surface-container-low p-5 rounded-2xl border border-outline-variant/30 text-left space-y-3.5 transition-all">
                  <div>
                    <label className="block font-body text-xs font-bold text-secondary mb-1">Tên tài khoản</label>
                    <div className="relative">
                      <User className="absolute left-3 top-1/2 -translate-y-1/2 text-outline w-4 h-4" />
                      <input
                        type="text"
                        placeholder="Nhập tên tài khoản của bạn"
                        value={authUsername}
                        onChange={(e) => setAuthUsername(e.target.value)}
                        className="w-full bg-white border border-outline-variant rounded-full py-2.5 pl-10 pr-4 focus:ring-2 focus:ring-primary/20 focus:border-primary outline-none transition-all font-body text-xs"
                      />
                    </div>
                  </div>
                  <div>
                    <label className="block font-body text-xs font-bold text-secondary mb-1">Mật khẩu</label>
                    <div className="relative">
                      <Lock className="absolute left-3 top-1/2 -translate-y-1/2 text-outline w-4 h-4" />
                      <input
                        type="password"
                        placeholder="Nhập mật khẩu"
                        value={authPassword}
                        onChange={(e) => setAuthPassword(e.target.value)}
                        className="w-full bg-white border border-outline-variant rounded-full py-2.5 pl-10 pr-4 focus:ring-2 focus:ring-primary/20 focus:border-primary outline-none transition-all font-body text-xs"
                      />
                    </div>
                  </div>

                  {errorMessage && <p className="mt-2 text-xs text-error font-medium">{errorMessage}</p>}
                  {successMessage && <p className="mt-2 text-xs text-green-600 font-medium">{successMessage}</p>}

                  <button type="submit" className="w-full bg-primary text-on-primary font-body text-xs font-bold py-2.5 rounded-full shadow-md hover:bg-primary/95 active:scale-95 transition-all cursor-pointer flex items-center justify-center gap-1.5">
                    Đăng Nhập
                  </button>
                </form>
              )}

              {authMode === 'register' && (
                <form onSubmit={handleRegister} className="bg-surface-container-low p-5 rounded-2xl border border-outline-variant/30 text-left space-y-3.5 transition-all">
                  <div className="grid grid-cols-1 sm:grid-cols-2 gap-3">
                    <div>
                      <label className="block font-body text-xs font-bold text-secondary mb-1">Tên tài khoản</label>
                      <div className="relative">
                        <User className="absolute left-3 top-1/2 -translate-y-1/2 text-outline w-4 h-4" />
                        <input
                          type="text"
                          placeholder="Chọn tên đăng nhập"
                          value={regUsername}
                          onChange={(e) => setRegUsername(e.target.value)}
                          className="w-full bg-white border border-outline-variant rounded-full py-2.5 pl-10 pr-4 focus:ring-2 focus:ring-primary/20 focus:border-primary outline-none transition-all font-body text-xs"
                        />
                      </div>
                    </div>
                    <div>
                      <label className="block font-body text-xs font-bold text-secondary mb-1">Mật khẩu</label>
                      <div className="relative">
                        <Lock className="absolute left-3 top-1/2 -translate-y-1/2 text-outline w-4 h-4" />
                        <input
                          type="password"
                          placeholder="Mật khẩu bảo mật"
                          value={regPassword}
                          onChange={(e) => setRegPassword(e.target.value)}
                          className="w-full bg-white border border-outline-variant rounded-full py-2.5 pl-10 pr-4 focus:ring-2 focus:ring-primary/20 focus:border-primary outline-none transition-all font-body text-xs"
                        />
                      </div>
                    </div>
                  </div>

                  <div className="grid grid-cols-1 sm:grid-cols-2 gap-3 border-t border-outline-variant/20 pt-3">
                    <div>
                      <label className="block font-body text-xs font-bold text-secondary mb-1">Tên của bạn</label>
                      <input
                        type="text"
                        placeholder="Ví dụ: Minh"
                        value={regName1}
                        onChange={(e) => setRegName1(e.target.value)}
                        className="w-full bg-white border border-outline-variant rounded-full py-2.5 px-4 focus:ring-2 focus:ring-primary/20 focus:border-primary outline-none transition-all font-body text-xs"
                      />
                    </div>
                    <div>
                      <label className="block font-body text-xs font-bold text-secondary mb-1">Tên người ấy</label>
                      <input
                        type="text"
                        placeholder="Ví dụ: Thảo"
                        value={regName2}
                        onChange={(e) => setRegName2(e.target.value)}
                        className="w-full bg-white border border-outline-variant rounded-full py-2.5 px-4 focus:ring-2 focus:ring-primary/20 focus:border-primary outline-none transition-all font-body text-xs"
                      />
                    </div>
                  </div>

                  <div>
                    <label className="block font-body text-xs font-bold text-secondary mb-1">Ngày bắt đầu yêu</label>
                    <input
                      type="date"
                      value={regStartDate}
                      onChange={(e) => setRegStartDate(e.target.value)}
                      className="w-full bg-white border border-outline-variant rounded-full py-2.5 px-4 focus:ring-2 focus:ring-primary/20 focus:border-primary outline-none transition-all font-body text-xs"
                    />
                  </div>

                  {errorMessage && <p className="mt-2 text-xs text-error font-medium">{errorMessage}</p>}
                  {successMessage && <p className="mt-2 text-xs text-green-600 font-medium">{successMessage}</p>}

                  <button type="submit" className="w-full bg-primary text-on-primary font-body text-xs font-bold py-2.5 rounded-full shadow-md hover:bg-primary/95 active:scale-95 transition-all cursor-pointer flex items-center justify-center gap-1.5">
                    Đăng Ký & Vào Câu Chuyện
                  </button>
                </form>
              )}
            </div>

            {/* Support Actions */}
            <div className="flex flex-col sm:flex-row gap-4 w-full max-w-md justify-center">
              <button
                onClick={onEnterDemoMode}
                className="flex-1 bg-white border border-outline-variant text-primary font-body text-sm font-bold py-4 px-8 rounded-full hover:bg-surface-container-high active:scale-95 transition-all shadow-sm cursor-pointer"
              >
                Vào thử Dashboard (Chế độ xem)
              </button>
              <button
                onClick={() => {
                  setCouple({ ...couple, isConnected: true });
                }}
                className="flex-1 bg-surface-container border border-outline-variant text-secondary font-body text-sm font-bold py-4 px-8 rounded-full hover:bg-surface-container-high active:scale-95 transition-all shadow-sm cursor-pointer"
              >
                Kết nối nhanh
              </button>
            </div>
          </div>
        ) : (
          /* STATE 2: Connected */
          <div className="w-full flex flex-col items-center">
            <div className="mb-6 opacity-80 animate-bounce" style={{ animationDuration: '4s' }}>
              <Sparkles className="w-12 h-12 text-tertiary" />
            </div>

            <div className="bg-white/70 backdrop-blur-md p-8 md:p-12 rounded-3xl border border-tertiary/20 shadow-2xl relative max-w-xl w-full">
              <div className="absolute -top-4 -right-4 bg-primary-container text-on-primary-container p-3 rounded-full heart-pulse shadow-md">
                <Heart className="w-6 h-6 text-primary fill-primary" />
              </div>

              <h2 className="font-headline text-2xl text-secondary font-bold mb-1">
                {couple.name1} & {couple.name2}
              </h2>

              <h1 className="font-headline text-4xl md:text-5xl text-primary font-bold mb-2">
                {daysTogether} ngày bên nhau
              </h1>

              <p className="font-body text-sm md:text-base text-secondary font-medium italic opacity-85">
                Kể từ ngày 15/02/2023 đến hôm nay
              </p>

              {/* Progress Slider (Visual Only for Landing, dynamic calculation) */}
              <div className="mt-8 w-64 md:w-80 mx-auto h-2 bg-secondary-container rounded-full relative overflow-hidden">
                <div className="absolute left-0 top-0 h-full bg-primary rounded-full transition-all duration-1000" style={{ width: '75%' }} />
              </div>
              <div className="mt-2 flex justify-between w-64 md:w-80 mx-auto text-xs text-on-surface-variant font-semibold">
                <span>Ngày bắt đầu</span>
                <span>Mãi mãi</span>
              </div>

              <div className="mt-10">
                <button
                  onClick={onEnterApp}
                  className="w-full bg-primary hover:bg-primary/95 text-on-primary font-body text-sm font-bold py-4 px-8 rounded-full shadow-lg hover:scale-[1.01] transition-all flex items-center justify-center gap-2 cursor-pointer"
                >
                  Vào Dashboard của Chúng Mình
                  <ArrowRight className="w-4 h-4" />
                </button>
              </div>
            </div>
          </div>
        )}

        {/* Value Proposition (Universal bottom text) */}
        <div className="max-w-2xl mt-12 mb-6">
          <h2 className="font-headline text-xl md:text-2xl text-on-surface font-bold mb-3">Mỗi giây phút bên nhau đều là một món quà.</h2>
          <p className="font-body text-sm text-on-surface-variant/90 leading-relaxed">
            Ghi lại những cột mốc quan trọng, chia sẻ những cảm xúc chân thành và cùng nhau xây dựng một kho tàng kỷ niệm không bao giờ phai nhòa.
          </p>
        </div>

        {/* Bottom Accents */}
        <div className="mt-6 flex gap-12 text-on-surface-variant/40">
          <Moon className="w-8 h-8" />
          <PartyPopper className="w-8 h-8" />
          <ImageIcon className="w-8 h-8" />
        </div>
      </main>

      {/* Footer Decors */}
      <footer className="relative z-10 w-full py-6 text-center px-6">
        <p className="font-body text-xs text-on-surface-variant/60 font-semibold">
          © 2026 Aura of Intimacy. Bảo mật & Riêng tư tuyệt đối cho đôi lứa.
        </p>
      </footer>
    </div>
  );
}
