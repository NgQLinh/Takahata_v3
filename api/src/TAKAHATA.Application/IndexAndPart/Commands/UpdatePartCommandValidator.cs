using FluentValidation;
using TAKAHATA.Contracts.IndexAndPart;

namespace TAKAHATA.Application.IndexAndPart.Commands
{
    public class UpdatePartCommandValidator : AbstractValidator<UpdatePartCommand>
    {
        public UpdatePartCommandValidator()
        {
            RuleFor(c => c.IndexCode).NotEmpty().WithMessage("Mã index không được để trống.");
            RuleFor(c => c.PartCode).NotEmpty().WithMessage("Mã part không được để trống.");

            RuleForEach(c => c.PartProcesses)
                .Must(process =>
                    !process.StartTime.HasValue ||
                    !process.EndTime.HasValue ||
                    process.EndTime.Value >= process.StartTime.Value)
                .WithMessage("Thời gian kết thúc phải lớn hơn hoặc bằng thời gian bắt đầu.");

            RuleForEach(c => c.PartProcesses)
                .Must(process =>
                    !process.StartTime.HasValue ||
                    !process.EndTime.HasValue ||
                    !HasSameSecond(process.StartTime.Value, process.EndTime.Value) ||
                    !HasRecordedMachineTime(process))
                .WithMessage(
                    "Giờ bắt đầu và kết thúc đang giống nhau nhưng vẫn có thời gian chạy, gá đặt hoặc chờ. " +
                    "Vui lòng kiểm tra và chỉnh lại dữ liệu.");
        }

        private static bool HasSameSecond(DateTime startTime, DateTime endTime) =>
            startTime.Year == endTime.Year &&
            startTime.Month == endTime.Month &&
            startTime.Day == endTime.Day &&
            startTime.Hour == endTime.Hour &&
            startTime.Minute == endTime.Minute &&
            startTime.Second == endTime.Second;

        private static bool HasRecordedMachineTime(PartProcessRequest process) =>
            (process.WorkingTime ?? 0) > 0 ||
            (process.SetupTime ?? 0) > 0 ||
            (process.WaitingTime ?? 0) > 0;
    }
}
