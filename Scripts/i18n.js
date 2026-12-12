/* =========================================================
   HAMA STUDIO — MULTI-LANGUAGE ENGINE (VI / EN / ZH)
   ========================================================= */
(function () {
    var STORAGE_KEY = 'hama-lang';
    var isApplying = false;
    var originalTextMap = new WeakMap();

    var FLAGS = {
        vi: '<svg class="flag-icon" viewBox="0 0 30 20" aria-hidden="true"><rect width="30" height="20" fill="#DA251D"/><polygon points="15,4 16.76,9.42 22.46,9.42 17.85,12.78 19.61,18.2 15,14.85 10.39,18.2 12.15,12.78 7.54,9.42 13.24,9.42" fill="#FFCD00"/></svg>',
        en: '<svg class="flag-icon" viewBox="0 0 30 20" aria-hidden="true"><clipPath id="ukc"><rect width="30" height="20" rx="2"/></clipPath><g clip-path="url(#ukc)"><rect width="30" height="20" fill="#012169"/><path d="M0,0 L30,20 M30,0 L0,20" stroke="#FFF" stroke-width="4"/><path d="M0,0 L30,20 M30,0 L0,20" stroke="#C8102E" stroke-width="2"/><path d="M15,0 V20 M0,10 H30" stroke="#FFF" stroke-width="6"/><path d="M15,0 V20 M0,10 H30" stroke="#C8102E" stroke-width="3.6"/></g></svg>',
        zh: '<svg class="flag-icon" viewBox="0 0 30 20" aria-hidden="true"><rect width="30" height="20" fill="#DE2910"/><polygon points="5.5,3 6.38,5.7 9.22,5.7 6.92,7.38 7.8,10.08 5.5,8.4 3.2,10.08 4.08,7.38 1.78,5.7 4.62,5.7" fill="#FFDE00"/><circle cx="11.2" cy="2.7" r="0.95" fill="#FFDE00"/><circle cx="13.2" cy="4.8" r="0.95" fill="#FFDE00"/><circle cx="13.2" cy="7.8" r="0.95" fill="#FFDE00"/><circle cx="11.2" cy="9.9" r="0.95" fill="#FFDE00"/></svg>'
    };

    var LANG_LABELS = {
        vi: 'Tiếng Việt',
        en: 'English',
        zh: '中文'
    };

    var EN_MONTHS = ['', 'January', 'February', 'March', 'April', 'May', 'June', 'July', 'August', 'September', 'October', 'November', 'December'];

    // Comprehensive dictionary: Vietnamese -> [English, Simplified Chinese]
    var RAW_DICT = {
        // Navbar, User Menu & Footer
        'Trang chủ': ['Home', '首页'],
        'Giới thiệu': ['About', '关于我们'],
        'Portfolio': ['Portfolio', '作品集'],
        'Gallery': ['Gallery', '画廊'],
        'Dịch vụ': ['Services', '服务项目'],
        'Đặt lịch chụp': ['Book a Shoot', '立即预约'],
        'Xin chào,': ['Hello,', '你好，'],
        'Lịch đã đặt': ['My Bookings', '我的预约'],
        'Giao diện': ['Appearance', '外观主题'],
        'Ngôn ngữ': ['Language', '语言'],
        'Sáng': ['Light', '浅色'],
        'Tối': ['Dark', '深色'],
        'Auto': ['Auto', '自动'],
        'Tự động': ['Auto', '自动'],
        'Auto (Sáng)': ['Auto (Light)', '自动 (浅色)'],
        'Auto (Tối)': ['Auto (Dark)', '自动 (深色)'],
        'Đăng xuất': ['Sign out', '退出登录'],
        'Đăng nhập': ['Sign in', '登录'],
        'ĐĂNG NHẬP': ['SIGN IN', '登录'],
        'Đăng ký': ['Sign up', '注册'],
        'Khám phá': ['Explore', '探索'],
        'KHÁM PHÁ': ['EXPLORE', '探索'],
        'Thông tin': ['Info', '信息'],
        'Đà Nẵng, Việt Nam': ['Da Nang, Vietnam', '越南 岘港'],
        '08:00 - 21:00 (Hằng ngày)': ['08:00 - 21:00 (Daily)', '08:00 - 21:00（每日）'],
        'Đối tác nghệ thuật': ['Artistic Partners', '艺术合作伙伴'],
        'Phục trang Trần Phú': ['Tran Phu Couture', '陈富定制礼服'],
        'Trở thành khách hàng': ['Become a Client', '成为客户'],
        'Kiến tạo những di sản hình ảnh vượt thời gian. Hama Studio là nơi câu chuyện của bạn trở thành nghệ thuật qua lăng kính chuyên nghiệp.': [
            'Crafting timeless visual legacies. Hama Studio is where your story becomes art through a professional lens.',
            '打造永恒的影像传承。Hama Studio 通过专业镜头，将您的故事化为艺术。'
        ],
        'Dự án nghệ thuật được phát triển với': ['An artistic project crafted with', '匠心打造的艺术项目，倾注'],
        'tại Đà Nẵng': ['in Da Nang', '于越南岘港'],
        'Tài khoản của tôi': ['My Account', '我的账户'],
        'Tài khoản & Giao diện': ['Account & Preferences', '账户与偏好'],

        // Home/Index
        'Lưu giữ': ['Capturing the', '定格'],
        'linh hồn': ['soul', '灵魂'],
        'khoảnh khắc': ['of every moment', '的每一刻'],
        'Hama Studio mang đến phong cách nhiếp ảnh Editorial đẳng cấp, giúp bạn tỏa sáng như trên bìa tạp chí thời trang.': [
            'Hama Studio delivers luxury editorial photography, helping you shine like a high-fashion magazine cover.',
            'Hama Studio 为您带来高端时尚杂志风格的摄影体验，助您绽放如封面大片般的迷人光彩。'
        ],
        'ĐẶT LỊCH NGAY': ['BOOK NOW', '立即预约'],
        'Đặt lịch ngay': ['Book Now', '立即预约'],
        'Khách hàng': ['Clients', '客户'],
        'Bộ ảnh cưới': ['Wedding Albums', '婚纱作品'],
        'Giải thưởng': ['Awards', '荣誉奖项'],
        'Làm việc chuyên nghiệp': ['Professional Workflow', '专业流程'],
        'Quy trình 4 bước tại Hama': ['Our 4-Step Process at Hama', 'Hama 四步拍摄流程'],
        'Tư vấn Concept': ['Concept Consultation', '主题方案咨询'],
        'Lắng nghe ý tưởng và xây dựng kịch bản chụp riêng biệt cho bạn.': [
            'Listening to your vision and crafting a bespoke shoot storyboard just for you.',
            '倾听您的想法，为您量身定制专属拍摄剧本与风格方案。'
        ],
        'Chuẩn bị & Makeup': ['Styling & Makeup', '造型与妆造准备'],
        'Đội ngũ Stylist giúp bạn chọn trang phục và makeup phù hợp nhất.': [
            'Our stylists curate the ideal wardrobe and makeup tailored to your concept.',
            '专业造型师团队为您甄选最契合主题的服装与妆容。'
        ],
        'Buổi chụp hình': ['The Photoshoot', '正式拍摄'],
        'Nhiếp ảnh gia giàu kinh nghiệm dẫn dắt cảm xúc và góc mặt.': [
            'Experienced photographers guide natural emotions and your most flattering angles.',
            '经验丰富的摄影师引导自然情绪，捕捉您最动人的角度。'
        ],
        'Hậu kỳ & Bàn giao': ['Retouching & Delivery', '精修与交付'],
        'Xử lý màu sắc nghệ thuật và bàn giao bộ ảnh chất lượng cao.': [
            'Artistic color grading and delivery of your high-resolution photo gallery.',
            '艺术级调色精修，高品质交付您的专属摄影作品集。'
        ],
        'Những tuyệt tác tiêu biểu': ['Signature Works', '精选代表作品'],
        'XEM TẤT CẢ TÁC PHẨM →': ['VIEW ALL WORKS →', '查看全部作品 →'],
        'Dịch vụ & Báo giá': ['Services & Pricing', '服务与报价'],
        'Lựa chọn gói trải nghiệm': ['Choose Your Experience', '选择您的专属套餐'],
        'Xem chi tiết': ['View details', '查看详情'],
        'XEM CHI TIẾT': ['VIEW DETAILS', '查看详情'],
        'nói về Hama': ['say about Hama', '对 Hama 的评价'],
        'Hơn 500+ đánh giá 5 sao trên Google & Facebook là động lực lớn nhất của chúng tôi.': [
            'Over 500+ 5-star reviews on Google & Facebook are our greatest motivation.',
            'Google 与 Facebook 上超过 500 条五星好评是我们前进的最大动力。'
        ],
        '"Bộ ảnh cưới của mình thật sự tuyệt vời. Cảm ơn Hama đã kiên nhẫn và giúp mình có được những khung hình tự nhiên nhất."': [
            '"Our wedding album turned out truly stunning. Thank you Hama for your patience and capturing our most natural moments."',
            '“我们的婚纱照美极了！感谢 Hama 团队的耐心引导，帮我们定格了最自然的瞬间。”'
        ],
        '"Phong cách làm việc cực kỳ chuyên nghiệp. Hình ảnh sản phẩm rất sắc nét, giúp thương hiệu của mình nổi bật hơn hẳn."': [
            '"Extremely professional workflow. The product photography is razor-sharp and elevated our brand immediately."',
            '“工作方式非常专业，产品照片质感极佳，让我们的品牌形象脱颖而出。”'
        ],
        'Bắt đầu ngay hôm nay': ['Start Today', '从今天开始'],
        'Sẵn sàng cùng Hama viết nên': ['Ready to write your', '准备好与 Hama 一起书写'],
        'câu chuyện của bạn?': ['story with Hama?', '您的专属故事了吗？'],
        'KHỞI ĐẦU NGAY': ['GET STARTED', '立即开启'],
        'LIÊN HỆ TƯ VẤN': ['CONTACT US', '联系咨询'],

        // Home/About
        'Hành trình 5 năm': ['5-Year Journey', '五年艺术历程'],
        'Nghệ thuật kể chuyện': ['The Art of Storytelling', '光影叙事艺术'],
        'qua lăng kính': ['Through the Lens', '透过镜头表达'],
        'Được thành lập từ năm 2019 tại Đà Nẵng, Hama Studio không chỉ đơn thuần là một đơn vị chụp ảnh. Chúng tôi là những người kể chuyện bằng ánh sáng, chuyên kiến tạo những khoảnh khắc mang tính di sản.': [
            'Founded in 2019 in Da Nang, Hama Studio is more than a photography studio. We are storytellers in light, dedicated to creating heirloom moments.',
            'Hama Studio 创立于 2019 年越南岘港，不仅是一家摄影工作室，更是用光影讲述故事、雕琢珍藏瞬间的艺术团队。'
        ],
        'Mỗi concept tại Hama đều được đầu tư tỉ mỉ từ khâu lên ý tưởng nghệ thuật, dàn dựng bối cảnh cho đến quy trình xử lý hậu kỳ tiêu chuẩn quốc tế. Chúng tôi tin rằng, mỗi cá nhân đều có một bản sắc độc nhất cần được tôn vinh.': [
            'Every concept at Hama is meticulously crafted from artistic direction and set design to international-standard post-production. We believe every individual has a unique identity worth celebrating.',
            'Hama 的每一个主题都从艺术构思、布景搭建到国际标准后期精修层层打磨。我们坚信每个人都拥有值得被铭记的独特魅力。'
        ],
        'Dự án': ['Projects', '完成项目'],
        'Năm': ['Years', '品牌历程'],
        'Hài lòng': ['Satisfaction', '客户满意度'],
        'Liên hệ': ['Contact', '联系我们'],
        'Bạn có một ý tưởng độc đáo hay muốn nhận báo giá chi tiết? Hãy để lại lời nhắn, đội ngũ của Hama sẽ phản hồi bạn trong vòng 24h.': [
            'Have a unique idea or want a detailed quote? Leave us a message and the Hama team will reply within 24 hours.',
            '有独特的拍摄想法或想获取详细报价？请给我们留言，Hama 团队将在 24 小时内回复您。'
        ],
        'Địa chỉ Studio': ['Studio Address', '工作室地址'],
        '123 Võ Nguyên Giáp, Quận Ngũ Hành Sơn, Đà Nẵng': ['123 Vo Nguyen Giap, Ngu Hanh Son Dist., Da Nang', '越南岘港市五行山区武元甲路 123 号'],
        'Điện thoại': ['Phone', '联系电话'],
        'Email liên hệ': ['Contact Email', '联系邮箱'],
        'Họ và tên của bạn': ['Your Full Name', '您的姓名'],
        'Địa chỉ Email': ['Email Address', '电子邮箱'],
        'Số điện thoại': ['Phone Number', '手机号码'],
        'Lựa chọn dịch vụ': ['Select Service', '选择服务'],
        '-- Chọn dịch vụ bạn quan tâm --': ['-- Select a service you are interested in --', '-- 请选择您感兴趣的服务 --'],
        'Phóng sự cưới': ['Wedding Photojournalism', '婚礼纪实摄影'],
        'Ảnh gia đình': ['Family Portrait', '家庭亲子照'],
        'Ảnh sản phẩm': ['Product Photography', '商业产品摄影'],
        'Yêu cầu khác': ['Other Requests', '其他定制需求'],
        'Lời nhắn của bạn': ['Your Message', '您的留言'],
        'GỬI YÊU CẦU LIÊN HỆ': ['SEND INQUIRY', '提交联系请求'],
        'VD: Nguyễn Văn A': ['e.g. John Nguyen', '例如：张明'],
        'Gửi yêu cầu hoặc ý tưởng của bạn cho Hama...': ['Share your request or creative idea with Hama...', '请告诉 Hama 您的拍摄想法或需求...'],

        // Home/Portfolio & Gallery
        '"Nơi cảm xúc được ghi lại qua ống kính chân thật nhất. Chúng tôi không chỉ chụp những gì bạn thấy, chúng tôi lưu giữ những gì bạn cảm nhận."': [
            '"Where emotions are captured through the most authentic lens. We do not just photograph what you see—we preserve what you feel."',
            '“用最真诚的镜头捕捉动人情感。我们不仅拍摄您所看到的，更珍藏您所感受到的。”'
        ],
        'Concept của năm': ['Concept of the Year', '年度精选主题'],
        'Sự kết hợp hoàn hảo giữa ánh sáng studio và nghệ thuật sắp đặt, kiến tạo nên chiều sâu không gian đầy mê hoặc.': [
            'A seamless blend of studio lighting and spatial art direction, creating captivating depth and mood.',
            '棚拍灯光与空间艺术陈设的完美融合，营造令人沉醉的画面层次与氛围。'
        ],
        'CHI TIẾT DỰ ÁN': ['PROJECT DETAILS', '项目详情'],
        'Định nghĩa lại': ['Redefining', '重新定义'],
        'thẩm mỹ': ['personal', '个人'],
        'cá nhân': ['aesthetics', '美学'],
        'Bộ sưu tập': ['Collection', '精选系列'],
        'Sắc màu sau ống kính': ['Colors Behind the Lens', '镜头背后的色彩'],
        'Hiện chưa có dự án nào trong Portfolio.': ['No projects in the Portfolio yet.', '作品集中暂无项目。'],
        'Khởi đầu câu chuyện của bạn': ['Begin Your Story', '开启您的故事'],
        'Hãy để Hama Studio cùng bạn lưu giữ những khoảnh khắc quý giá nhất bằng sự tận tâm và chuyên nghiệp hàng đầu.': [
            'Let Hama Studio preserve your most treasured moments with dedication and world-class artistry.',
            '让 Hama Studio 以极致的匠心与专业，为您珍藏最宝贵的瞬间。'
        ],
        'ĐẶT LỊCH CHỤP NGAY': ['BOOK A SHOOT NOW', '立即预约拍摄'],
        '"Nghệ thuật là sự đóng băng của cảm xúc"': ['"Art is the preservation of pure emotion"', '“艺术是情感的永恒定格”'],
        'Tất cả': ['All', '全部'],
        'Ảnh cưới': ['Wedding', '婚纱'],
        'Chân dung': ['Portrait', '人像'],
        'Thiên nhiên': ['Nature', '自然'],
        'Gia đình': ['Family', '家庭'],
        'Chưa có ảnh trong gallery.': ['No photos in the gallery yet.', '画廊中暂无照片。'],
        'Khám phá nhiều hơn từ Hama': ['Discover More from Hama', '探索更多 Hama 作品'],
        'XEM PORTFOLIO ĐẦY ĐỦ': ['VIEW FULL PORTFOLIO', '查看完整作品集'],

        // Home/Services & ServiceDetail
        'Dịch vụ của chúng tôi': ['Our Services', '我们的服务'],
        'Chúng tôi tin rằng chất lượng nhiếp ảnh là một khoản đầu tư cho tương lai. Mỗi gói dịch vụ đều được thiết kế để tối ưu hóa trải nghiệm cá nhân của bạn.': [
            'We believe fine photography is an investment for the future. Every package is thoughtfully crafted to elevate your personal experience.',
            '我们相信高品质摄影是面向未来的珍贵投资，每一套方案都为您优化专属体验。'
        ],
        'Tất cả danh mục': ['All Categories', '全部分类'],
        'Tìm kiếm': ['Search', '搜索'],
        'Tìm kiếm gói dịch vụ...': ['Search photography packages...', '搜索摄影套餐...'],
        'Concept Giáng Sinh': ['Christmas Concept', '圣诞限定主题'],
        'Mang hơi ấm mùa đông vào khung hình. Trải nghiệm không gian studio chuẩn Bắc Âu, kiến tạo những kỷ niệm ấm áp nhất.': [
            'Bring winter warmth into every frame. Experience a Nordic-inspired studio setting crafted for your coziest memories.',
            '将冬日暖意融入每一帧画面，体验北欧风格影棚，定格温馨回忆。'
        ],
        'Concept trang trí độc quyền': ['Exclusive set design', '独家定制场景布置'],
        '120 phút chụp hình chuyên nghiệp': ['120-minute professional photoshoot', '120 分钟专业拍摄'],
        'Stylist hỗ trợ tận nơi': ['Dedicated on-site stylist', '造型师全程现场协助'],
        'ĐẶT LỊCH TRẢI NGHIỆM': ['BOOK THIS EXPERIENCE', '预约此主题体验'],
        'Gói chụp phổ biến': ['Popular Packages', '热门拍摄套餐'],
        'Tư vấn kịch bản và Concept miễn phí cho mọi gói chụp.': ['Complimentary concept & storyboard consultation with every package.', '所有套餐均免费提供主题策划与脚本咨询。'],
        'Hiện chưa có dịch vụ nào.': ['No services available yet.', '暂无可用服务。'],
        'Bạn cần một concept riêng biệt?': ['Need a Custom Concept?', '需要专属定制主题吗？'],
        'Nếu các gói dịch vụ trên chưa phù hợp, đừng ngần ngại liên hệ để chúng tôi thiết kế một kịch bản chụp dành riêng cho ý tưởng của bạn.': [
            'If none of the packages above fit your vision, reach out and we will design a custom photoshoot tailored to your idea.',
            '如果以上套餐尚不完全符合您的构想，欢迎随时联系我们，为您量身定制拍摄方案。'
        ],
        'Chi tiết gói dịch vụ': ['Package Details', '套餐详情'],
        'Đặc quyền trong gói chụp': ['Included Privileges', '套餐专属权益'],
        'Chưa có thông tin đặc quyền cho gói này.': ['No privileges listed for this package yet.', '该套餐暂无专属权益说明。'],
        'Dịch vụ bổ sung ưu đãi': ['Optional Add-on Services', '优惠增值服务'],
        'Không có dịch vụ bổ sung nào.': ['No add-on services available.', '暂无可选增值服务。'],
        'TIẾN HÀNH ĐẶT LỊCH NGAY': ['PROCEED TO BOOKING', '立即前往预约'],
        'Đánh giá dịch vụ': ['Service Reviews', '服务评价'],
        'Nhận xét của khách hàng': ['Client Testimonials', '客户评价'],
        'Chưa có đánh giá nào cho gói dịch vụ này.': ['No reviews for this package yet.', '该套餐暂无评价。'],
        'Các đánh giá thực tế sẽ hiển thị tại đây sau khi khách hàng hoàn tất lịch chụp và phản hồi.': [
            'Verified client reviews will appear here after shoots are completed.',
            '客户完成拍摄并提交反馈后，真实评价将显示在此处。'
        ],
        'Các gói chụp liên quan': ['Related Packages', '相关推荐套餐'],
        'Xem tất cả →': ['View all →', '查看全部 →'],
        'Chưa có gói dịch vụ liên quan nào.': ['No related packages yet.', '暂无相关套餐。'],

        // Account Pages
        'Chào mừng trở lại': ['Welcome Back', '欢迎回来'],
        'Nhập thông tin tài khoản để tiếp tục trải nghiệm nghệ thuật tại Hama.': [
            'Sign in to continue your artistic journey with Hama Studio.',
            '请输入账户信息，继续您的 Hama 艺术摄影之旅。'
        ],
        'Tên đăng nhập': ['Username', '用户名'],
        'Mật khẩu': ['Password', '密码'],
        'Quên mật khẩu?': ['Forgot password?', '忘记密码？'],
        'hoặc': ['or', '或'],
        'Tiếp tục với Google': ['Continue with Google', '使用 Google 继续'],
        'Tiếp tục với Facebook': ['Continue with Facebook', '使用 Facebook 继续'],
        'Bạn chưa có tài khoản?': ["Don't have an account?", '还没有账户？'],
        'Đăng ký thành viên': ['Create an account', '注册会员'],
        'Tạo tài khoản': ['Create Account', '创建账户'],
        'Bắt đầu hành trình lưu giữ những khoảnh khắc tuyệt vời nhất cùng chúng tôi.': [
            'Begin your journey of preserving your finest moments with us.',
            '开启与我们共同珍藏最美瞬间的旅程。'
        ],
        'Họ': ['Last Name', '姓'],
        'Tên': ['First Name', '名'],
        'Xác nhận mật khẩu': ['Confirm Password', '确认密码'],
        'Tôi đồng ý với': ['I agree to Hama’s', '我同意 Hama 的'],
        'Điều khoản dịch vụ': ['Terms of Service', '服务条款'],
        'và': ['and', '和'],
        'Chính sách bảo mật': ['Privacy Policy', '隐私政策'],
        'của Hama.': ['', '。'],
        'TẠO TÀI KHOẢN THÀNH VIÊN': ['CREATE MEMBER ACCOUNT', '创建会员账户'],
        'Đã có tài khoản?': ['Already have an account?', '已有账户？'],
        'Đăng nhập ngay': ['Sign in now', '立即登录'],
        'Tối thiểu 8 ký tự': ['Minimum 8 characters', '至少 8 个字符'],
        'Nhập lại mật khẩu': ['Re-enter password', '再次输入密码'],
        'Hồ sơ cá nhân': ['Personal Profile', '个人资料'],
        'Thông tin cá nhân': ['Personal Info', '个人信息'],
        'Thông báo': ['Notifications', '消息通知'],
        'Bảo mật & OTP': ['Security & OTP', '安全与验证'],
        'Chi tiết tài khoản': ['Account Details', '账户详情'],
        'Chỉnh sửa thông tin': ['Edit Information', '编辑信息'],
        'Họ và tên lót': ['Last & Middle Name', '姓氏'],
        'Tên người dùng': ['Username', '用户名'],
        'Giới tính': ['Gender', '性别'],
        'Nam': ['Male', '男'],
        'Nữ': ['Female', '女'],
        'Khác': ['Other', '其他'],
        'Ngày sinh': ['Date of Birth', '出生日期'],
        'Địa chỉ thường trú': ['Residential Address', '常住地址'],
        'Hủy bỏ': ['Cancel', '取消'],
        'HỦY BỎ': ['CANCEL', '取消'],
        'Lưu thay đổi': ['Save Changes', '保存更改'],
        'Hoạt động gần đây': ['Recent Activity', '近期动态'],
        'Xem tất cả': ['View all', '查看全部'],
        'Ngày chụp': ['Shoot Date', '拍摄日期'],
        'Trạng thái': ['Status', '状态'],
        'Tổng tiền': ['Total', '总金额'],

        // Booking/Index
        'Thanh toán': ['Payment', '支付'],
        'Hoàn tất': ['Complete', '完成'],
        'Thông tin đặt lịch': ['Booking Details', '预约信息'],
        '1. Chọn gói chụp': ['1. Choose a Package', '1. 选择拍摄套餐'],
        'Vui lòng nhấp chọn 1 dịch vụ bên dưới': ['Please select a service below', '请在下方选择一项服务'],
        'Tìm kiếm gói chụp nhanh...': ['Quick search packages...', '快速搜索拍摄套餐...'],
        'Không tìm thấy gói phù hợp...': ['No matching packages found...', '未找到匹配的套餐...'],
        '2. Dịch vụ đi kèm': ['2. Add-on Services', '2. 附加服务'],
        'Vui lòng chọn gói chụp để hiển thị các dịch vụ đi kèm...': ['Select a package to view available add-on services...', '请先选择拍摄套餐以显示可选附加服务...'],
        'Gói chụp này không có dịch vụ đi kèm thêm.': ['This package has no optional add-on services.', '该套餐暂无可选附加服务。'],
        '3. Chi tiết buổi chụp': ['3. Shoot Details', '3. 拍摄详情'],
        'Khu vực chụp hình *': ['Shoot Area *', '拍摄区域 *'],
        '-- Tỉnh/Thành phố --': ['-- Province / City --', '-- 省 / 市 --'],
        '-- Quận/Huyện --': ['-- District --', '-- 区 / 县 --'],
        '-- Phường/Xã --': ['-- Ward / Commune --', '-- 街道 / 乡 --'],
        'Địa chỉ chi tiết *': ['Detailed Address *', '详细地址 *'],
        'VD: 100 Trần Phú, Hà Tĩnh (tự động điền khu vực ở trên)': [
            'e.g. 100 Tran Phu, Ha Tinh (auto-fills area above)',
            '例如：100 Tran Phu, Ha Tinh（自动填充上方区域）'
        ],
        'Số điện thoại liên hệ *': ['Contact Phone *', '联系电话 *'],
        'Ví dụ: 0336 486 377': ['e.g. 0336 486 377', '例如：0336 486 377'],
        'Ghi chú yêu cầu đặc biệt': ['Special Requests & Notes', '特殊需求与备注'],
        'Nhập ghi chú của bạn (Ví dụ: Concept cô dâu cổ điển, tone màu ấm, makeup nhẹ nhàng...)': [
            'Enter your notes (e.g. Classic bridal concept, warm tones, natural makeup...)',
            '请输入您的备注（例如：复古新娘主题、暖色调、自然淡妆...）'
        ],
        '4. Thời gian mong muốn': ['4. Preferred Schedule', '4. 预约时间'],
        'Khung giờ buổi chụp': ['Time Slot', '拍摄时段'],
        'Tóm tắt lịch đặt': ['Booking Summary', '预约摘要'],
        'Gói chụp:': ['Package:', '拍摄套餐：'],
        'Ngày chụp:': ['Date:', '拍摄日期：'],
        'Khung giờ:': ['Time Slot:', '拍摄时段：'],
        'Địa điểm:': ['Location:', '拍摄地点：'],
        'Chưa nhập địa chỉ': ['No address entered', '未填写地址'],
        'Dịch vụ thêm:': ['Add-ons:', '附加服务：'],
        'Phí di chuyển (': ['Travel fee (', '交通费（'],
        'Miễn phí': ['Free', '免费'],
        'TỔNG CỘNG': ['TOTAL', '合计'],
        'TIẾN HÀNH THANH TOÁN': ['PROCEED TO PAYMENT', '前往支付'],
        'Thanh toán dịch vụ': ['Checkout', '服务支付'],
        'Vui lòng chọn hình thức thanh toán để tiếp tục quy trình đặt lịch': [
            'Please choose a payment option to complete your reservation',
            '请选择支付方式以继续完成预约流程'
        ],
        '1. Lựa chọn hình thức thanh toán': ['1. Choose Payment Plan', '1. 选择支付比例'],
        'Đặt cọc trước 30%': ['30% Deposit', '预付 30% 定金'],
        'Thanh toán cọc để giữ chỗ lịch chụp nhanh chóng. Phần còn lại 70% sẽ thanh toán sau khi hoàn tất buổi chụp.': [
            'Pay a deposit to quickly lock in your slot. The remaining 70% is paid after your photoshoot.',
            '支付定金即可快速锁定档期，余款 70% 将于拍摄完成后支付。'
        ],
        'Cọc cần thanh toán:': ['Deposit due:', '需付定金：'],
        'Thanh toán 100%': ['Pay 100% Full', '全额支付 100%'],
        'Thanh toán toàn bộ chi phí trong một giao dịch. Tiết kiệm thời gian, nhận trọn gói ưu đãi kèm quà tặng đặc biệt.': [
            'Pay the full amount in one transaction. Save time and enjoy exclusive perks and complimentary gifts.',
            '一次付清全部费用，省心省时，尊享全套礼遇与专属赠礼。'
        ],
        'Tổng thanh toán:': ['Total due:', '应付总额：'],
        '2. Chọn phương thức chuyển tiền': ['2. Payment Method', '2. 选择支付方式'],
        'Chuyển khoản bằng mã VietQR (Khuyên dùng)': ['VietQR Bank Transfer (Recommended)', 'VietQR 扫码转账（推荐）'],
        'Mã QR động tự động điền sẵn số tiền và nội dung chuyển khoản an toàn.': [
            'Dynamic QR automatically fills in the exact amount and transfer reference securely.',
            '动态二维码自动填入准确金额与转账备注，安全快捷。'
        ],
        'Thẻ ATM nội địa / Internet Banking': ['Local ATM Card / Internet Banking', '本地银行卡 / 网上银行'],
        'Thanh toán an toàn qua cổng ngân hàng Việt Nam.': ['Secure checkout via Vietnam domestic banking gateway.', '通过越南本地银行支付网关安全付款。'],
        'Thẻ Visa / Mastercard / JCB quốc tế': ['International Visa / Mastercard / JCB', '国际信用卡 Visa / Mastercard / JCB'],
        'Hỗ trợ tất cả các thẻ tín dụng quốc tế an toàn tuyệt đối.': ['Supports all major international credit cards securely.', '全面支持主流国际信用卡，安全可靠。'],
        'Thông tin chuyển tiền': ['Payment Details', '转账信息'],
        'Quét Mã QR VietQR': ['Scan VietQR Code', '扫描 VietQR 二维码'],
        'Mở ứng dụng Ngân hàng di động (Mobile Banking) của bạn và thực hiện quét mã QR trên để tự động điền thông tin giao dịch.': [
            'Open your Mobile Banking app and scan the QR code above to auto-fill your transaction details.',
            '打开您的手机银行 App 扫描上方二维码，即可自动填入转账信息。'
        ],
        'Cổng thanh toán thẻ': ['Card Payment Gateway', '银行卡支付'],
        'Số thẻ ngân hàng': ['Card Number', '银行卡号'],
        'Hạn sử dụng': ['Expiry Date', '有效期'],
        'Mã bảo mật CVV': ['CVV Security Code', '安全码 CVV'],
        'Họ tên chủ thẻ': ['Cardholder Name', '持卡人姓名'],
        'Thông tin giao dịch': ['Transaction Summary', '交易详情'],
        'Số tiền thanh toán:': ['Amount due:', '支付金额：'],
        'Nội dung chuyển khoản:': ['Transfer note:', '转账备注：'],
        'Hình thức:': ['Plan:', '方式：'],
        'Đặt cọc trước (30%)': ['Deposit (30%)', '预付定金（30%）'],
        'Thanh toán toàn bộ (100%)': ['Full Payment (100%)', '全额支付（100%）'],
        'Quay lại': ['Back', '返回'],
        'Xác nhận đã thanh toán': ['Confirm Payment', '确认已支付'],
        'Chưa đầy đủ thông tin': ['Incomplete Information', '信息尚未填写完整'],
        'Đã hiểu': ['Got it', '知道了'],
        'Đang đối soát giao dịch': ['Verifying Transaction', '正在核对交易'],
        'Hama Studio đang kết nối cổng ngân hàng để đối soát giao dịch VietQR tự động. Vui lòng không đóng trình duyệt...': [
            'Hama Studio is connecting to the bank gateway to verify your VietQR transfer automatically. Please do not close this tab...',
            'Hama Studio 正在连接银行网关自动核对您的 VietQR 转账，请勿关闭浏览器...'
        ],
        'Không khả dụng': ['Unavailable', '不可预约'],
        'Hết chỗ': ['Full', '已约满'],

        // Booking/MyBookings & PayRemaining
        'Quản lý lịch đặt của bạn': ['Manage Your Bookings', '管理您的预约记录'],
        'ĐẶT BUỔI CHỤP MỚI': ['BOOK A NEW SHOOT', '预约新拍摄'],
        'Chờ xác nhận': ['Pending', '待确认'],
        'Đã xác nhận': ['Confirmed', '已确认'],
        'Đã đặt cọc': ['Deposit Paid', '已付定金'],
        'Hoàn thành': ['Completed', '已完成'],
        'Đã hủy': ['Cancelled', '已取消'],
        'Mã số đơn:': ['Order ID:', '订单编号：'],
        'Ngày chụp hình:': ['Shoot Date:', '拍摄日期：'],
        'Khung giờ chụp:': ['Time Slot:', '拍摄时段：'],
        'Địa điểm chụp:': ['Location:', '拍摄地点：'],
        'Trạng thái thanh toán:': ['Payment Status:', '支付状态：'],
        'Đủ 100%': ['Paid 100%', '已全额支付'],
        'Đã cọc 30%': ['30% Deposit Paid', '已付 30% 定金'],
        'Chưa nộp tiền': ['Unpaid', '未付款'],
        'Đánh giá của bạn:': ['Your review:', '您的评价：'],
        'Tổng chi phí': ['Total Cost', '总费用'],
        'Hủy lịch': ['Cancel', '取消预约'],
        'Thanh toán 70%': ['Pay 70% Balance', '支付 70% 余款'],
        'Đã đánh giá': ['Reviewed', '已评价'],
        'Đánh giá': ['Review', '评价'],
        'Xem chi tiết đơn hàng & lựa chọn →': ['View order details & options →', '查看订单详情与选项 →'],
        'Bạn chưa thực hiện cuộc đặt lịch nào': ["You haven't made any bookings yet", '您还没有任何预约记录'],
        'Hãy để chúng tôi đồng hành cùng những khoảnh khắc đẹp nhất của bạn!': [
            'Let us accompany you in capturing your most beautiful moments!',
            '让我们陪伴您定格最美好的瞬间！'
        ],
        'Không tìm thấy lịch đặt nào ở trạng thái này.': ['No bookings found with this status.', '该状态下暂无预约记录。'],
        'Đánh giá dịch vụ Hama': ['Review Hama Service', '评价 Hama 服务'],
        'Tên dịch vụ': ['Service Name', '服务名称'],
        'Trải nghiệm của bạn là động lực phát triển lớn nhất của Hama Studio. Vui lòng chia sẻ cảm nhận chân thực nhé!': [
            'Your experience drives Hama Studio forward. Please share your honest thoughts with us!',
            '您的体验是 Hama Studio 不断进步的最大动力，欢迎分享您的真实感受！'
        ],
        'Nội dung bình luận của bạn *': ['Your Review *', '您的评价内容 *'],
        'Nhập cảm nhận về nước ảnh, thái độ phục vụ của nhiếp ảnh gia...': [
            'Share your thoughts on image quality, photographer service...',
            '请分享您对成片质感、摄影师服务态度的感受...'
        ],
        'GỬI ĐÁNH GIÁ': ['SUBMIT REVIEW', '提交评价'],
        'Chi tiết yêu cầu đặt lịch': ['Booking Specification', '预约订单详情'],
        'Mô tả gói dịch vụ': ['Package Description', '套餐说明'],
        'Lựa chọn & Thông tin của bạn': ['Your Selections & Details', '您的选择与信息'],
        'Mã đơn hàng:': ['Order ID:', '订单号：'],
        'Trạng thái đơn:': ['Order Status:', '订单状态：'],
        'Ghi chú & Lựa chọn dịch vụ bổ sung:': ['Notes & Add-on Selections:', '备注与附加服务选择：'],
        'Không có ghi chú.': ['No notes.', '无备注。'],
        'Không có ghi chú hoặc yêu cầu đặc biệt nào được ghi nhận.': ['No notes or special requests recorded.', '未记录任何备注或特殊需求。'],
        'Đã thanh toán / đặt cọc:': ['Paid / Deposit:', '已付 / 定金：'],
        'Còn lại cần nộp:': ['Remaining Balance:', '待付余款：'],
        'Tổng chi phí thực tế:': ['Actual Total Cost:', '实际总费用：'],
        'Đã có bộ ảnh hoàn tất!': ['Your photo album is ready!', '您的精修相册已就绪！'],
        'Ekip Hama đã hoàn thành xuất sắc album ảnh của bạn.': [
            'The Hama team has finished editing and delivered your photo album.',
            'Hama 团队已为您精心完成全部照片的后期制作。'
        ],
        'Tải Album': ['Download Album', '下载相册'],
        'Đang xử lý hậu kỳ ảnh...': ['Editing your photos...', '正在后期精修中...'],
        'Ekip đang chỉnh sửa bộ ảnh chụp của bạn. Vui lòng đợi nhé!': [
            'Our team is carefully retouching your photoshoot. Please check back soon!',
            '团队正在精心修图，请耐心等待！'
        ],
        'ĐÓNG LẠI': ['CLOSE', '关闭'],
        'Xác nhận hủy lịch': ['Confirm Cancellation', '确认取消预约'],
        'Giữ lại': ['Keep Booking', '保留预约'],
        'Xác nhận hủy': ['Confirm Cancel', '确认取消'],
        'Thanh toán nốt số dư còn lại': ['Pay Remaining Balance', '支付剩余尾款'],
        'Thông tin lịch đặt': ['Booking Information', '预约信息'],
        'Gói dịch vụ đã chọn': ['Selected Package', '已选套餐'],
        'Chi tiết dòng tiền': ['Payment Breakdown', '费用明细'],
        'Tổng tiền dịch vụ:': ['Service Total:', '服务总价：'],
        'Đã đặt cọc 30%:': ['30% Deposit Paid:', '已付 30% 定金：'],
        'SỐ DƯ CẦN THANH TOÁN (70%):': ['REMAINING BALANCE (70%):', '待付余款（70%）：'],
        'Thực hiện thanh toán': ['Complete Payment', '完成支付'],
        'Nội dung ck:': ['Transfer Ref:', '转账备注：'],
        'Quét mã QR trên để tự động nhập đầy đủ số tiền và thông tin giao dịch của lịch đặt này.': [
            'Scan the QR code above to auto-fill the exact balance and transaction reference.',
            '扫描上方二维码即可自动填入本订单的准确尾款金额和交易备注。'
        ],
        'Thẻ ATM nội địa': ['Local ATM Card', '本地银行卡'],
        'Tên chủ thẻ': ['Cardholder Name', '持卡人姓名'],
        'Hủy': ['Cancel', '取消'],
        'Đã chuyển khoản': ['I Have Transferred', '我已完成转账']
    };

    var DICT = {};
    Object.keys(RAW_DICT).forEach(function (k) {
        DICT[k.replace(/\s+/g, ' ').trim()] = RAW_DICT[k];
    });

    function readLang() {
        try {
            var val = localStorage.getItem(STORAGE_KEY);
            if (val === 'en' || val === 'zh' || val === 'vi') return val;
        } catch (e) { }
        return 'vi';
    }

    function writeLang(lang) {
        try {
            localStorage.setItem(STORAGE_KEY, lang);
        } catch (e) { }
    }

    function translateString(rawText, lang) {
        if (!rawText || lang === 'vi') return rawText;
        var idx = lang === 'en' ? 0 : 1;

        var leadMatch = rawText.match(/^\s*/);
        var trailMatch = rawText.match(/\s*$/);
        var lead = leadMatch ? leadMatch[0] : '';
        var trail = trailMatch ? trailMatch[0] : '';
        var trimmed = rawText.trim();
        if (!trimmed) return rawText;

        var norm = trimmed.replace(/\s+/g, ' ');
        if (DICT[norm]) {
            return lead + DICT[norm][idx] + trail;
        }

        // Dynamic patterns
        // 1. Calendar month: "Tháng 12, 2026"
        var mCal = norm.match(/^Tháng\s+(\d{1,2}),\s*(\d{4})$/);
        if (mCal) {
            var mNum = parseInt(mCal[1], 10);
            if (lang === 'en') return lead + (EN_MONTHS[mNum] || ('Month ' + mNum)) + ', ' + mCal[2] + trail;
            if (lang === 'zh') return lead + mCal[2] + '年' + mNum + '月' + trail;
        }

        // 2. Weekday headers inside calendar
        var weekMap = {
            'T2': ['Mo', '一'],
            'T3': ['Tu', '二'],
            'T4': ['We', '三'],
            'T5': ['Th', '四'],
            'T6': ['Fr', '五'],
            'T7': ['Sa', '六'],
            'CN': ['Su', '日']
        };
        if (weekMap[norm]) {
            return lead + weekMap[norm][idx] + trail;
        }

        // 3. Copyright line
        var mCopy = norm.match(/^©\s*(\d{4})\s*HAMA STUDIO\.\s*BẢO LƯU MỌI QUYỀN\.$/i);
        if (mCopy) {
            return lead + (lang === 'en'
                ? '© ' + mCopy[1] + ' HAMA STUDIO. ALL RIGHTS RESERVED.'
                : '© ' + mCopy[1] + ' HAMA STUDIO. 保留所有权利。') + trail;
        }

        // 4. Distance result text
        var mDistFree = norm.match(/^Khoảng cách \(Ô tô\):\s*(\d+)\s*km\s*-\s*Miễn phí di chuyển$/);
        if (mDistFree) {
            return lead + (lang === 'en'
                ? 'Driving distance: ' + mDistFree[1] + ' km - Free travel'
                : '驾车距离：' + mDistFree[1] + ' 公里 - 免交通费') + trail;
        }
        var mDistFee = norm.match(/^Khoảng cách \(Ô tô\):\s*(\d+)\s*km\s*-\s*Phí di chuyển:\s*(.+)$/);
        if (mDistFee) {
            return lead + (lang === 'en'
                ? 'Driving distance: ' + mDistFee[1] + ' km - Travel fee: ' + mDistFee[2]
                : '驾车距离：' + mDistFee[1] + ' 公里 - 交通费：' + mDistFee[2]) + trail;
        }

        // 5. Zalo consultation line
        if (norm.indexOf('Hoặc tư vấn trực tiếp qua Zalo:') === 0) {
            var rest = norm.slice('Hoặc tư vấn trực tiếp qua Zalo:'.length);
            return lead + (lang === 'en' ? 'Or chat directly via Zalo:' : '或通过 Zalo 直接咨询：') + rest + trail;
        }

        // 6. Auto-fill address hint
        if (norm.indexOf('Đang tự động nhận diện khu vực') === 0) {
            return lead + (lang === 'en' ? 'Detecting area from your address...' : '正在自动识别地址所属区域...') + trail;
        }
        if (norm.indexOf('Đã tự động điền khu vực:') === 0) {
            return lead + (lang === 'en' ? 'Auto-filled area:' : '已自动填充区域：') + trail;
        }
        if (norm.indexOf('. Nhấn nút xác nhận') === 0) {
            return lead + (lang === 'en' ? '. Click confirm (✓) to pin location & calculate fee.' : '。点击确认（✓）定位并计算交通费。') + trail;
        }

        // 7. Remaining slot notice
        if (norm === 'Khung giờ này còn trống') {
            return lead + (lang === 'en' ? 'Remaining slots for this time:' : '该时段剩余名额：') + trail;
        }
        if (norm === 'suất.') {
            return lead + (lang === 'en' ? 'slot(s).' : '个。') + trail;
        }

        // 8. Partial colon/suffix match (e.g. "Khách hàng:")
        if (norm.endsWith(':') && DICT[norm.slice(0, -1)]) {
            return lead + DICT[norm.slice(0, -1)][idx] + (lang === 'zh' ? '：' : ':') + trail;
        }

        return rawText;
    }

    function shouldSkipElement(el) {
        if (!el || el.nodeType !== 1) return false;
        var tag = el.tagName;
        if (tag === 'SCRIPT' || tag === 'STYLE' || tag === 'NOSCRIPT' || tag === 'CODE' || tag === 'PRE' || tag === 'TEXTAREA') {
            return true;
        }
        if (el.hasAttribute('data-no-i18n')) return true;
        return false;
    }

    function translateSubtree(root, lang) {
        if (!root) return;
        isApplying = true;
        try {
            var walker = document.createTreeWalker(
                root,
                NodeFilter.SHOW_TEXT,
                {
                    acceptNode: function (node) {
                        var parent = node.parentElement;
                        if (!parent) return NodeFilter.FILTER_REJECT;
                        var cur = parent;
                        while (cur && cur !== root.parentElement) {
                            if (shouldSkipElement(cur)) return NodeFilter.FILTER_REJECT;
                            cur = cur.parentElement;
                        }
                        if (!node.nodeValue || !node.nodeValue.trim()) return NodeFilter.FILTER_SKIP;
                        return NodeFilter.FILTER_ACCEPT;
                    }
                }
            );

            var textNodes = [];
            var n;
            while ((n = walker.nextNode())) textNodes.push(n);

            for (var i = 0; i < textNodes.length; i++) {
                var node = textNodes[i];
                if (!originalTextMap.has(node)) {
                    originalTextMap.set(node, node.nodeValue);
                }
                var orig = originalTextMap.get(node);
                var target = lang === 'vi' ? orig : translateString(orig, lang);
                if (node.nodeValue !== target) {
                    node.nodeValue = target;
                }
            }

            // Translate placeholders, titles, aria-labels
            var attrs = ['placeholder', 'title', 'aria-label'];
            var elems = root.querySelectorAll ? root.querySelectorAll('[placeholder],[title],[aria-label]') : [];
            for (var j = 0; j < elems.length; j++) {
                var el = elems[j];
                if (el.closest && el.closest('[data-no-i18n]')) continue;
                for (var a = 0; a < attrs.length; a++) {
                    var attrName = attrs[a];
                    if (!el.hasAttribute(attrName)) continue;
                    var origKey = 'i18nOrig' + attrName.replace(/[^a-z]/gi, '');
                    if (el.dataset[origKey] === undefined) {
                        el.dataset[origKey] = el.getAttribute(attrName) || '';
                    }
                    var origAttr = el.dataset[origKey];
                    var newAttr = lang === 'vi' ? origAttr : translateString(origAttr, lang);
                    if (el.getAttribute(attrName) !== newAttr) {
                        el.setAttribute(attrName, newAttr);
                    }
                }
            }
        } finally {
            isApplying = false;
        }
    }

    function updateSwitcherUI(lang) {
        document.documentElement.setAttribute('lang', lang === 'zh' ? 'zh-CN' : lang);
        document.querySelectorAll('.js-lang-current-flag').forEach(function (el) {
            el.innerHTML = FLAGS[lang] || FLAGS.vi;
        });
        document.querySelectorAll('.js-lang-current-label').forEach(function (el) {
            el.textContent = LANG_LABELS[lang] || LANG_LABELS.vi;
        });
        document.querySelectorAll('.lang-opt-btn').forEach(function (btn) {
            var active = btn.getAttribute('data-lang-value') === lang;
            btn.classList.toggle('active', active);
            btn.setAttribute('aria-checked', active ? 'true' : 'false');
        });
    }

    function apply(langOverride) {
        var lang = langOverride || readLang();
        updateSwitcherUI(lang);
        translateSubtree(document.body, lang);
        if (window.HamaTheme && typeof window.HamaTheme.refresh === 'function') {
            window.HamaTheme.refresh();
        }
    }

    window.HamaI18n = {
        get: readLang,
        t: function (text) {
            return translateString(text, readLang());
        },
        apply: apply,
        set: function (lang, evt) {
            if (evt && typeof evt.stopPropagation === 'function') evt.stopPropagation();
            var normalized = (lang === 'en' || lang === 'zh') ? lang : 'vi';
            writeLang(normalized);
            apply(normalized);
        }
    };

    var observerTimer = null;
    function startObserver() {
        if (!window.MutationObserver || !document.body) return;
        var observer = new MutationObserver(function () {
            if (isApplying) return;
            var lang = readLang();
            if (lang === 'vi') return;
            if (observerTimer) clearTimeout(observerTimer);
            observerTimer = setTimeout(function () {
                translateSubtree(document.body, readLang());
            }, 60);
        });
        observer.observe(document.body, { childList: true, subtree: true, characterData: true });
    }

    document.addEventListener('DOMContentLoaded', function () {
        apply(readLang());
        startObserver();
    });

    window.addEventListener('storage', function (e) {
        if (e.key === STORAGE_KEY || e.key === null) {
            apply(readLang());
        }
    });
})();
