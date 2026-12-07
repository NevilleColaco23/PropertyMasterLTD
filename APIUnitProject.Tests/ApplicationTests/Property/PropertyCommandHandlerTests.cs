using Moq;
using PropertyMaster.Application.Common.Audit;
using PropertyMaster.Application.Common.Dependencies.DataAccess;
using PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories;
using PropertyMaster.Application.Dependencies.Services;
using PropertyMaster.Application.Property.CreateProperty;
using PropertyMaster.Application.Property.DeleteProperty;
using PropertyMaster.Application.Property.UpdateProperty;
using PropEntity = PropertyMaster.Domain.Property.Property;
using RoomEntity = PropertyMaster.Domain.Property.Room;
using PropertyAuditEntity = PropertyMaster.Domain.Property.PropertyAudit;
using CreateRoomDto = PropertyMaster.Application.Property.CreateProperty.RoomDto;
using UpdateRoomDto = PropertyMaster.Application.Property.UpdateProperty.RoomDto;

namespace APIUnitProject.Tests.ApplicationTests.PropertyHandlers
{
    public class CreatePropertyCommandHandlerTests
    {
        private readonly Mock<IUnitOfWork> _mockUnitOfWork;
        private readonly Mock<IPropertyRepository> _mockPropertyRepository;
        private readonly Mock<IRoomRepository> _mockRoomRepository;
        private readonly Mock<ICurrentUserService> _mockCurrentUserService;
        private readonly Mock<IAuditService> _mockAuditService;
        private readonly CreatePropertyCommandHandler _handler;

        public CreatePropertyCommandHandlerTests()
        {
            _mockUnitOfWork = new Mock<IUnitOfWork>();
            _mockPropertyRepository = new Mock<IPropertyRepository>();
            _mockRoomRepository = new Mock<IRoomRepository>();
            _mockCurrentUserService = new Mock<ICurrentUserService>();
            _mockAuditService = new Mock<IAuditService>();

            _mockUnitOfWork.Setup(u => u.Properties).Returns(_mockPropertyRepository.Object);
            _mockUnitOfWork.Setup(u => u.Rooms).Returns(_mockRoomRepository.Object);
            _mockCurrentUserService.Setup(s => s.UserId).Returns("1");

            _handler = new CreatePropertyCommandHandler(_mockUnitOfWork.Object, _mockCurrentUserService.Object, _mockAuditService.Object);
        }

        [Fact]
        public async Task Handle_NoRooms_ThrowsInvalidOperationException()
        {
            var command = new CreatePropertyCommand(true)
            {
                Name = "Test Property",
                Rooms = new List<CreateRoomDto>()
            };

            await Assert.ThrowsAsync<InvalidOperationException>(() => _handler.Handle(command, CancellationToken.None));
            _mockPropertyRepository.Verify(r => r.Add(It.IsAny<PropEntity>(), default), Times.Never);
        }

        [Fact]
        public async Task Handle_ValidCommand_AddsPropertyAndRoomsAndSavesChanges()
        {
            var command = new CreatePropertyCommand(true)
            {
                Name = "Test Property",
                Rooms = new List<CreateRoomDto>
                {
                    new() { RoomCode = "R1", RoomName = "Room 1", Active = true }
                }
            };

            PropEntity? addedProperty = null;
            _mockPropertyRepository
                .Setup(r => r.Add(It.IsAny<PropEntity>(), default))
                .Callback<PropEntity, CancellationToken>((p, _) => addedProperty = p)
                .ReturnsAsync((PropEntity p, CancellationToken _) => p);

            RoomEntity? addedRoom = null;
            _mockRoomRepository
                .Setup(r => r.Add(It.IsAny<RoomEntity>(), default))
                .Callback<RoomEntity, CancellationToken>((r, _) => addedRoom = r)
                .ReturnsAsync((RoomEntity r, CancellationToken _) => r);

            var result = await _handler.Handle(command, CancellationToken.None);

            Assert.NotNull(addedProperty);
            Assert.Equal("Test Property", addedProperty!.Name);
            _mockPropertyRepository.Verify(r => r.Add(It.IsAny<PropEntity>(), default), Times.Once);
            // Rooms are stored in the Room collection only; the property is not re-saved with a rooms list
            _mockRoomRepository.Verify(r => r.Add(It.IsAny<RoomEntity>(), default), Times.Once);
            Assert.Equal("R1", addedRoom!.RoomCode);
            Assert.Equal(addedProperty.Id, addedRoom.PropertyId);
            _mockPropertyRepository.Verify(r => r.Update(It.IsAny<PropEntity>(), default), Times.Never);
            _mockUnitOfWork.Verify(u => u.SaveChanges(), Times.AtLeastOnce);
        }
    }

    public class DeletePropertyCommandHandlerTests
    {
        private readonly Mock<IUnitOfWork> _mockUnitOfWork;
        private readonly Mock<IPropertyRepository> _mockPropertyRepository;
        private readonly Mock<IRoomRepository> _mockRoomRepository;
        private readonly Mock<IPropertyAuditRepository> _mockPropertyAuditRepository;
        private readonly Mock<IRoomAuditRepository> _mockRoomAuditRepository;
        private readonly Mock<ICurrentUserService> _mockCurrentUserService;
        private readonly Mock<IAuditService> _mockAuditService;
        private readonly DeletePropertyCommandHandler _handler;

        public DeletePropertyCommandHandlerTests()
        {
            _mockUnitOfWork = new Mock<IUnitOfWork>();
            _mockPropertyRepository = new Mock<IPropertyRepository>();
            _mockRoomRepository = new Mock<IRoomRepository>();
            _mockPropertyAuditRepository = new Mock<IPropertyAuditRepository>();
            _mockRoomAuditRepository = new Mock<IRoomAuditRepository>();
            _mockCurrentUserService = new Mock<ICurrentUserService>();
            _mockAuditService = new Mock<IAuditService>();

            _mockUnitOfWork.Setup(u => u.Properties).Returns(_mockPropertyRepository.Object);
            _mockUnitOfWork.Setup(u => u.Rooms).Returns(_mockRoomRepository.Object);
            _mockUnitOfWork.Setup(u => u.PropertyAudits).Returns(_mockPropertyAuditRepository.Object);
            _mockUnitOfWork.Setup(u => u.RoomAudits).Returns(_mockRoomAuditRepository.Object);
            _mockCurrentUserService.Setup(s => s.UserId).Returns("1");

            _handler = new DeletePropertyCommandHandler(_mockUnitOfWork.Object, _mockCurrentUserService.Object, _mockAuditService.Object);
        }

        [Fact]
        public async Task Handle_PropertyNotFound_ThrowsKeyNotFoundException()
        {
            _mockPropertyRepository.Setup(r => r.GetByIdAsync(99)).ReturnsAsync((PropEntity?)null);

            var command = new DeletePropertyCommand { Id = 99 };

            await Assert.ThrowsAsync<KeyNotFoundException>(() => _handler.Handle(command, CancellationToken.None));
        }

        [Fact]
        public async Task Handle_ExistingProperty_SoftDeletesAndSavesChanges()
        {
            var property = new PropEntity("Test Property", true)
            {
                Id = 1
            };
            _mockPropertyRepository.Setup(r => r.GetByIdAsync(1)).ReturnsAsync(property);
            _mockRoomRepository.Setup(r => r.GetRoomsByPropertyIdAsync(1)).ReturnsAsync(new List<RoomEntity>());

            var command = new DeletePropertyCommand { Id = 1 };

            await _handler.Handle(command, CancellationToken.None);

            _mockPropertyRepository.Verify(r => r.Update(It.IsAny<PropEntity>(), default), Times.Once);
            _mockPropertyAuditRepository.Verify(r => r.Add(It.IsAny<PropertyAuditEntity>(), default), Times.Once);
            _mockUnitOfWork.Verify(u => u.SaveChanges(), Times.AtLeastOnce);
        }

        [Fact]
        public async Task Handle_ExistingProperty_ArchivesTheRoomsFromTheRoomCollection()
        {
            _mockPropertyRepository.Setup(r => r.GetByIdAsync(1)).ReturnsAsync(new PropEntity("Test Property", true) { Id = 1 });
            _mockRoomRepository.Setup(r => r.GetRoomsByPropertyIdAsync(1)).ReturnsAsync(new List<RoomEntity>
            {
                new(1, "R1", "Room 1", true, "") { Id = 10 },
                new(1, "R2", "Room 2", true, "") { Id = 11 }
            });

            PropertyAuditEntity? audit = null;
            _mockPropertyAuditRepository
                .Setup(r => r.Add(It.IsAny<PropertyAuditEntity>(), default))
                .Callback<PropertyAuditEntity, CancellationToken>((a, _) => audit = a);

            await _handler.Handle(new DeletePropertyCommand { Id = 1 }, CancellationToken.None);

            Assert.NotNull(audit);
            Assert.Equal(new[] { "R1", "R2" }, audit!.Rooms.Select(r => r.RoomCode));
            _mockRoomRepository.Verify(r => r.Update(It.Is<RoomEntity>(x => x.IsDeleted && !x.Active), default), Times.Exactly(2));
        }
    }

    public class UpdatePropertyCommandHandlerTests
    {
        private readonly Mock<IUnitOfWork> _mockUnitOfWork;
        private readonly Mock<IPropertyRepository> _mockPropertyRepository;
        private readonly Mock<IRoomRepository> _mockRoomRepository;
        private readonly Mock<ICurrentUserService> _mockCurrentUserService;
        private readonly Mock<IAuditService> _mockAuditService;
        private readonly UpdatePropertyCommandHandler _handler;

        public UpdatePropertyCommandHandlerTests()
        {
            _mockUnitOfWork = new Mock<IUnitOfWork>();
            _mockPropertyRepository = new Mock<IPropertyRepository>();
            _mockRoomRepository = new Mock<IRoomRepository>();
            _mockCurrentUserService = new Mock<ICurrentUserService>();
            _mockAuditService = new Mock<IAuditService>();

            _mockUnitOfWork.Setup(u => u.Properties).Returns(_mockPropertyRepository.Object);
            _mockUnitOfWork.Setup(u => u.Rooms).Returns(_mockRoomRepository.Object);
            _mockCurrentUserService.Setup(s => s.UserId).Returns("1");

            _handler = new UpdatePropertyCommandHandler(_mockUnitOfWork.Object, _mockCurrentUserService.Object, _mockAuditService.Object);
        }

        [Fact]
        public async Task Handle_NoRooms_ThrowsInvalidOperationException()
        {
            var command = new UpdatePropertyCommand
            {
                Id = 1,
                Name = "Test Property",
                Rooms = new List<UpdateRoomDto>()
            };

            await Assert.ThrowsAsync<InvalidOperationException>(() => _handler.Handle(command, CancellationToken.None));
        }

        [Fact]
        public async Task Handle_PropertyNotFound_ThrowsKeyNotFoundException()
        {
            var command = new UpdatePropertyCommand
            {
                Id = 99,
                Name = "Test Property",
                Rooms = new List<UpdateRoomDto>
                {
                    new() { RoomCode = "R1", RoomName = "Room 1", Active = true }
                }
            };

            _mockPropertyRepository.Setup(r => r.GetByIdAsync(99)).ReturnsAsync((PropEntity?)null);

            await Assert.ThrowsAsync<KeyNotFoundException>(() => _handler.Handle(command, CancellationToken.None));
        }

        [Fact]
        public async Task Handle_ValidCommand_UpdatesPropertyAndSavesChanges()
        {
            var existingProperty = new PropEntity("Old Name", true)
            {
                Id = 1
            };

            _mockPropertyRepository.Setup(r => r.GetByIdAsync(1)).ReturnsAsync(existingProperty);
            _mockRoomRepository.Setup(r => r.GetRoomsByPropertyIdAsync(1)).ReturnsAsync(new List<RoomEntity>());
            _mockPropertyRepository
                .Setup(r => r.Update(It.IsAny<PropEntity>(), default))
                .ReturnsAsync((PropEntity p, CancellationToken _) => p);

            var command = new UpdatePropertyCommand
            {
                Id = 1,
                Name = "New Name",
                Rooms = new List<UpdateRoomDto>
                {
                    new() { Id = 0, RoomCode = "R1", RoomName = "Room 1", Active = true }
                }
            };

            await _handler.Handle(command, CancellationToken.None);

            _mockPropertyRepository.Verify(r => r.Update(It.IsAny<PropEntity>(), default), Times.Once);
            _mockRoomRepository.Verify(r => r.Add(It.IsAny<RoomEntity>(), default), Times.Once);
            _mockUnitOfWork.Verify(u => u.SaveChanges(), Times.AtLeastOnce);
        }
    }
}
