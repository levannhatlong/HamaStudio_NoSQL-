using System;
using System.Configuration;
using System.Net;
using System.Net.Mail;
using System.Text;

namespace HamaStudio.Helpers
{
    public class EmailHelper
    {
        // Khuyến nghị điền SMTP_EMAIL và SMTP_PASSWORD trong file .env (đã nằm trong .gitignore)
        private static string GetSenderEmail()
        {
            return EnvConfig.Get("SMTP_EMAIL", "SmtpEmail");
        }

        private static string GetAppPassword()
        {
            string raw = EnvConfig.Get("SMTP_PASSWORD", "SmtpPassword");
            return raw.Replace(" ", "").Trim();
        }

        public static bool IsSmtpConfigured()
        {
            string fromEmail = GetSenderEmail();
            string fromPassword = GetAppPassword();
            return !string.IsNullOrWhiteSpace(fromEmail)
                && !fromEmail.Equals("your_email@gmail.com", StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(fromPassword)
                && !fromPassword.Equals("your_app_password", StringComparison.OrdinalIgnoreCase);
        }

        private static bool SendEmail(string toEmail, string subject, string htmlBody, out string errorMessage)
        {
            errorMessage = "";
            if (string.IsNullOrWhiteSpace(toEmail))
            {
                errorMessage = "Khách hàng chưa có địa chỉ email.";
                return false;
            }

            if (!IsSmtpConfigured())
            {
                errorMessage = "Chưa điền SMTP_EMAIL và SMTP_PASSWORD trong file .env.";
                return false;
            }

            string fromEmail = GetSenderEmail();
            string fromPassword = GetAppPassword();

            try
            {
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | SecurityProtocolType.Tls11 | SecurityProtocolType.Tls;

                using (var smtp = new SmtpClient("smtp.gmail.com", 587))
                {
                    smtp.EnableSsl = true;
                    smtp.DeliveryMethod = SmtpDeliveryMethod.Network;
                    smtp.UseDefaultCredentials = false;
                    smtp.Credentials = new NetworkCredential(fromEmail, fromPassword);
                    smtp.Timeout = 15000;

                    using (var message = new MailMessage())
                    {
                        message.From = new MailAddress(fromEmail, "Hama Studio", Encoding.UTF8);
                        message.To.Add(new MailAddress(toEmail.Trim()));
                        message.Subject = subject;
                        message.SubjectEncoding = Encoding.UTF8;
                        message.IsBodyHtml = true;
                        message.Body = htmlBody;
                        message.BodyEncoding = Encoding.UTF8;
                        smtp.Send(message);
                    }
                }
                return true;
            }
            catch (SmtpException ex)
            {
                string detail = ex.Message ?? "";
                if (detail.IndexOf("5.7.8", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    detail.IndexOf("Username and Password not accepted", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    detail.IndexOf("Authentication Required", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    errorMessage = "Gmail từ chối đăng nhập. Hãy kiểm tra lại địa chỉ Gmail và Mật khẩu ứng dụng 16 ký tự.";
                }
                else
                {
                    errorMessage = "Lỗi gửi mail: " + detail;
                }
                System.Diagnostics.Debug.WriteLine("Email Send Error: " + detail);
                return false;
            }
            catch (Exception ex)
            {
                errorMessage = "Lỗi gửi email: " + ex.Message;
                System.Diagnostics.Debug.WriteLine("Email Send Error: " + ex.Message);
                return false;
            }
        }

        public static bool SendReminderEmail(string toEmail, string hoTen, string tenDichVu, string ngayChup, string khungGio, string diaDiem, out string errorMessage)
        {
            string body = $@"
                <div style='font-family: Arial, sans-serif; max-width: 600px; margin: 0 auto; border: 1px solid #eee; border-radius: 8px; padding: 24px;'>
                    <h2 style='color: #c5a880; text-align: center; letter-spacing: 2px;'>HAMA STUDIO</h2>
                    <p>Xin chào <strong>{WebUtility.HtmlEncode(hoTen)}</strong>,</p>
                    <p>Đây là thông báo nhắc nhở lịch hẹn chụp hình của bạn tại Hama Studio. Chi tiết như sau:</p>
                    <ul style='list-style-type: none; padding: 0; line-height: 1.8;'>
                        <li>📸 <strong>Dịch vụ:</strong> {WebUtility.HtmlEncode(tenDichVu)}</li>
                        <li>🗓 <strong>Ngày chụp:</strong> {WebUtility.HtmlEncode(ngayChup)}</li>
                        <li>⏰ <strong>Khung giờ:</strong> {WebUtility.HtmlEncode(khungGio)}</li>
                        <li>📍 <strong>Địa điểm:</strong> {WebUtility.HtmlEncode(diaDiem)}</li>
                    </ul>
                    <p>Vui lòng sắp xếp thời gian đến đúng giờ để ekip chuẩn bị tốt nhất cho buổi chụp của bạn nhé!</p>
                    <hr style='border: none; border-top: 1px solid #eee; margin: 20px 0;' />
                    <p style='font-size: 12px; color: #888; text-align: center;'>Hotline hỗ trợ: +84 336 486 377 | Hama Studio Đà Nẵng</p>
                </div>";

            return SendEmail(toEmail, "Nhắc nhở: Lịch chụp hình của bạn tại Hama Studio", body, out errorMessage);
        }

        public static bool SendBookingConfirmationEmail(string toEmail, string hoTen, int maDatLich, string tenDichVu, string ngayChup, string khungGio, string diaDiem, decimal tongTien, decimal daThanhToan, out string errorMessage)
        {
            string body = $@"
                <div style='font-family: Arial, sans-serif; max-width: 600px; margin: 0 auto; border: 1px solid #eee; border-radius: 8px; padding: 24px;'>
                    <h2 style='color: #c5a880; text-align: center; letter-spacing: 2px;'>HAMA STUDIO</h2>
                    <p>Xin chào <strong>{WebUtility.HtmlEncode(hoTen)}</strong>,</p>
                    <p>Hama Studio đã tiếp nhận đơn đặt lịch <strong>#LD{maDatLich:D4}</strong> của bạn:</p>
                    <ul style='list-style-type: none; padding: 0; line-height: 1.8;'>
                        <li>📸 <strong>Dịch vụ:</strong> {WebUtility.HtmlEncode(tenDichVu)}</li>
                        <li>🗓 <strong>Ngày chụp:</strong> {WebUtility.HtmlEncode(ngayChup)} ({WebUtility.HtmlEncode(khungGio)})</li>
                        <li>📍 <strong>Địa điểm:</strong> {WebUtility.HtmlEncode(diaDiem)}</li>
                        <li>💳 <strong>Tổng chi phí:</strong> {tongTien:N0} ₫ (Đã thanh toán: {daThanhToan:N0} ₫)</li>
                    </ul>
                    <p>Đội ngũ tư vấn sẽ xác nhận lịch của bạn trong thời gian sớm nhất.</p>
                </div>";

            return SendEmail(toEmail, $"Xác nhận tiếp nhận đặt lịch #LD{maDatLich:D4} - Hama Studio", body, out errorMessage);
        }

        public static bool SendPasswordResetEmail(string toEmail, string hoTen, string otpCode, out string errorMessage)
        {
            string body = $@"
                <div style='font-family: Arial, sans-serif; max-width: 600px; margin: 0 auto; border: 1px solid #eee; border-radius: 8px; padding: 24px;'>
                    <h2 style='color: #c5a880; text-align: center; letter-spacing: 2px;'>HAMA STUDIO</h2>
                    <p>Xin chào <strong>{WebUtility.HtmlEncode(hoTen)}</strong>,</p>
                    <p>Mã xác nhận đặt lại mật khẩu tài khoản Hama Studio của bạn là:</p>
                    <div style='text-align: center; margin: 24px 0;'>
                        <span style='display: inline-block; font-size: 28px; font-weight: bold; letter-spacing: 6px; padding: 12px 28px; background: #f8f7f5; border: 1px solid #c5a880; border-radius: 8px; color: #1a1a1a;'>{WebUtility.HtmlEncode(otpCode)}</span>
                    </div>
                    <p style='font-size: 13px; color: #666;'>Mã có hiệu lực trong vòng 10 phút. Nếu bạn không yêu cầu đặt lại mật khẩu, vui lòng bỏ qua email này.</p>
                </div>";

            return SendEmail(toEmail, "Mã xác nhận đặt lại mật khẩu - Hama Studio", body, out errorMessage);
        }

        public static bool SendContactConfirmationEmail(string toEmail, string hoTen, string dichVuQuanTam, out string errorMessage)
        {
            string body = $@"
                <div style='font-family: Arial, sans-serif; max-width: 600px; margin: 0 auto; border: 1px solid #eee; border-radius: 8px; padding: 24px;'>
                    <h2 style='color: #c5a880; text-align: center; letter-spacing: 2px;'>HAMA STUDIO</h2>
                    <p>Xin chào <strong>{WebUtility.HtmlEncode(hoTen)}</strong>,</p>
                    <p>Cảm ơn bạn đã gửi yêu cầu liên hệ về dịch vụ <strong>{WebUtility.HtmlEncode(string.IsNullOrEmpty(dichVuQuanTam) ? "Tư vấn chụp ảnh" : dichVuQuanTam)}</strong>.</p>
                    <p>Đội ngũ Hama Studio đã ghi nhận thông tin và sẽ phản hồi bạn trong vòng 24 giờ.</p>
                </div>";

            return SendEmail(toEmail, "Hama Studio đã tiếp nhận yêu cầu liên hệ của bạn", body, out errorMessage);
        }
    }
}
