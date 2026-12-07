using System;

namespace PropertyMaster.Application.Dependencies.Services;

public interface IDateTime
{
    DateTime Now { get; }
}
